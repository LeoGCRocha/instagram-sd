using Instagram.Application;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Photos;

public sealed class ConfirmPhotoUploadTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly RecordingPublisher _publisher = new();
    private readonly ServiceProvider _services;

    public ConfirmPhotoUploadTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddApplication()
            .AddSingleton<IPhotoUploadedPublisher>(_publisher)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Matching_upload_confirms_the_photo()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        var outcome = await ConfirmAsync(photo.ObjectKey, 2_000);

        Assert.Equal(ConfirmUploadOutcome.Confirmed, outcome);
        var stored = await LoadAsync(photo.Id);
        Assert.Equal(PhotoStatus.Uploaded, stored.Status);
        Assert.NotNull(stored.UploadedAt);
    }

    [Fact]
    public async Task Replayed_event_reports_already_confirmed_and_changes_nothing()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);
        await ConfirmAsync(photo.ObjectKey, 2_000);
        var firstStamp = (await LoadAsync(photo.Id)).UploadedAt;

        var outcome = await ConfirmAsync(photo.ObjectKey, 2_000);

        Assert.Equal(ConfirmUploadOutcome.AlreadyConfirmed, outcome);
        Assert.Equal(firstStamp, (await LoadAsync(photo.Id)).UploadedAt);
    }

    [Fact]
    public async Task Size_mismatch_rejects_the_photo_with_a_reason()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        var outcome = await ConfirmAsync(photo.ObjectKey, 9_999);

        Assert.Equal(ConfirmUploadOutcome.Rejected, outcome);
        var stored = await LoadAsync(photo.Id);
        Assert.Equal(PhotoStatus.Error, stored.Status);
        Assert.Contains("9999", stored.FailureReason, StringComparison.Ordinal);
        Assert.Equal(ConfirmUploadOutcome.Rejected, await ConfirmAsync(photo.ObjectKey, 2_000)); // a failed photo stays failed
    }

    [Fact]
    public async Task Confirmed_and_replayed_events_both_publish_photo_uploaded()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        await ConfirmAsync(photo.ObjectKey, 2_000);
        var first = Assert.Single(_publisher.Published);
        Assert.Equal(photo.Id, first.PhotoId);
        Assert.Equal(photo.OwnerId, first.OwnerId);
        Assert.Equal(photo.CreatedAt, first.CreatedAt);

        await ConfirmAsync(photo.ObjectKey, 2_000); // redelivery

        Assert.Equal(2, _publisher.Published.Count);
    }

    [Fact]
    public async Task Rejected_and_unknown_uploads_publish_nothing()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        await ConfirmAsync(photo.ObjectKey, 9_999);
        await ConfirmAsync($"photos/{Guid.NewGuid()}/{Guid.NewGuid()}", 1);

        Assert.Empty(_publisher.Published);
    }

    [Fact]
    public async Task A_crash_between_confirming_and_publishing_is_repaired_by_the_redelivery()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);
        _publisher.FailNext = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => ConfirmAsync(photo.ObjectKey, 2_000));
        Assert.Equal(PhotoStatus.Uploaded, (await LoadAsync(photo.Id)).Status); // confirmed, but never announced
        Assert.Empty(_publisher.Published);

        var outcome = await ConfirmAsync(photo.ObjectKey, 2_000); // SQS redelivers the message

        Assert.Equal(ConfirmUploadOutcome.AlreadyConfirmed, outcome);
        Assert.Equal(photo.Id, Assert.Single(_publisher.Published).PhotoId);
    }

    [Fact]
    public async Task Unknown_key_is_reported_as_not_found()
    {
        Assert.Equal(ConfirmUploadOutcome.PhotoNotFound, await ConfirmAsync($"photos/{Guid.NewGuid()}/{Guid.NewGuid()}", 1));
    }

    [Fact]
    public async Task Concurrent_confirmations_have_exactly_one_winner()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ConfirmAsync(photo.ObjectKey, 2_000)));

        Assert.Equal(1, outcomes.Count(o => o == ConfirmUploadOutcome.Confirmed));
        Assert.Equal(7, outcomes.Count(o => o == ConfirmUploadOutcome.AlreadyConfirmed));
    }

    private async Task<ConfirmUploadOutcome> ConfirmAsync(string objectKey, long size)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IConfirmPhotoUpload>()
            .ExecuteAsync(objectKey, size, CancellationToken.None);
    }

    private async Task<Photo> SeedPendingPhotoAsync(long size)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();

        var owner = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        var photo = Photo.Create(owner.Id, "sunset", null, "image/jpeg", size, TimeProvider.System);
        db.Users.Add(owner);
        db.Photos.Add(photo);
        await db.SaveChangesAsync();

        return photo;
    }

    private async Task<Photo> LoadAsync(Guid id)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InstagramDbContext>()
            .Photos.AsNoTracking().SingleAsync(p => p.Id == id);
    }
}
