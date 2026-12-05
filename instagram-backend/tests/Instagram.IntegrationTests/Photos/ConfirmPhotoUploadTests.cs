using Instagram.Application;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Photos;

public sealed class ConfirmPhotoUploadTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;

    public ConfirmPhotoUploadTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddApplication()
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
    public async Task Unknown_key_is_reported_as_not_found()
    {
        Assert.Equal(ConfirmUploadOutcome.PhotoNotFound, await ConfirmAsync($"photos/{Guid.NewGuid()}/{Guid.NewGuid()}", 1));
    }

    [Fact]
    public async Task Confirming_records_exactly_one_announcement_with_the_photo_data()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        await ConfirmAsync(photo.ObjectKey, 2_000);

        var message = Assert.Single(await OutboxFor(photo.Id));
        Assert.Equal(OutboxMessageTypes.PhotoUploaded, message.Type);
        Assert.Null(message.ProcessedAt);
        Assert.Contains($"\"photoId\":\"{photo.Id}\"", message.Payload, StringComparison.Ordinal);
        Assert.Contains($"\"ownerId\":\"{photo.OwnerId}\"", message.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_replay_does_not_record_a_second_announcement()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        await ConfirmAsync(photo.ObjectKey, 2_000);
        await ConfirmAsync(photo.ObjectKey, 2_000);

        Assert.Single(await OutboxFor(photo.Id));
    }

    [Fact]
    public async Task Rejected_uploads_record_no_announcement()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        await ConfirmAsync(photo.ObjectKey, 9_999);

        Assert.Empty(await OutboxFor(photo.Id));
    }

    [Fact]
    public async Task Concurrent_confirmations_have_exactly_one_winner_and_one_announcement()
    {
        var photo = await SeedPendingPhotoAsync(size: 2_000);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ConfirmAsync(photo.ObjectKey, 2_000)));

        Assert.Equal(1, outcomes.Count(o => o == ConfirmUploadOutcome.Confirmed));
        Assert.Equal(7, outcomes.Count(o => o == ConfirmUploadOutcome.AlreadyConfirmed));
        Assert.Single(await OutboxFor(photo.Id)); // the stampede that used to publish up to 8 events now records one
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

    private async Task<List<OutboxMessage>> OutboxFor(Guid photoId)
    {
        await using var scope = _services.CreateAsyncScope();
        var needle = photoId.ToString();
        return await scope.ServiceProvider.GetRequiredService<InstagramDbContext>()
            .OutboxMessages.AsNoTracking().Where(m => m.Payload.Contains(needle)).ToListAsync();
    }
}
