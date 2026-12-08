using Instagram.Application;
using Instagram.Application.Photos.Upload;
using Instagram.Domain;
using Instagram.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Instagram.IntegrationTests.Photos;

/// <summary>
/// POST /photos against real Postgres. The signer is a fake here: these tests are about idempotency and the race;
/// the S3 signer gets its own tests against floci.
/// </summary>
public sealed class RequestPhotoUploadTests : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly ServiceProvider _services;

    public RequestPhotoUploadTests(PostgresFixture postgres) =>
        _services = new ServiceCollection()
            .AddPersistence(postgres.ConnectionString)
            .AddPhotoUploadRequests()
            .AddSingleton<IUploadUrlSigner, FakeSigner>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task First_request_creates_a_pending_photo_and_returns_an_upload_url()
    {
        var owner = await SeedUserAsync();

        var result = await RequestAsync(Command(owner, "key-1"));

        Assert.Equal(RequestPhotoUploadOutcome.Created, result.Outcome);
        var photo = Assert.Single(await PhotosOf(owner));
        Assert.Equal(photo.Id, result.PhotoId);
        Assert.Equal(PhotoStatus.Pending, photo.Status);
        Assert.Equal(2_000, photo.SizeBytes);
        Assert.NotNull(result.Upload);
        Assert.Contains(photo.ObjectKey, result.Upload.Url.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_key_returns_the_same_photo_and_creates_nothing_new()
    {
        var owner = await SeedUserAsync();
        var first = await RequestAsync(Command(owner, "key-1"));

        var second = await RequestAsync(Command(owner, "key-1"));

        Assert.Equal(RequestPhotoUploadOutcome.Replayed, second.Outcome);
        Assert.Equal(first.PhotoId, second.PhotoId);
        Assert.NotNull(second.Upload); // the client lost the first response, so it still needs a URL
        Assert.Single(await PhotosOf(owner));
    }

    [Fact]
    public async Task Concurrent_identical_requests_create_exactly_one_photo()
    {
        var owner = await SeedUserAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RequestAsync(Command(owner, "key-1"))));

        Assert.Equal(1, results.Count(r => r.Outcome == RequestPhotoUploadOutcome.Created));
        Assert.Equal(7, results.Count(r => r.Outcome == RequestPhotoUploadOutcome.Replayed));
        Assert.Single(results.Select(r => r.PhotoId).Distinct()); // every loser got the WINNER's photo
        Assert.Single(await PhotosOf(owner)); // and no loser left an orphan Pending photo behind
    }

    [Fact]
    public async Task A_different_key_creates_a_different_photo()
    {
        var owner = await SeedUserAsync();

        var first = await RequestAsync(Command(owner, "key-1"));
        var second = await RequestAsync(Command(owner, "key-2"));

        Assert.Equal(RequestPhotoUploadOutcome.Created, second.Outcome);
        Assert.NotEqual(first.PhotoId, second.PhotoId);
        Assert.Equal(2, (await PhotosOf(owner)).Count);
    }

    [Fact]
    public async Task The_same_key_from_another_owner_is_independent()
    {
        var ana = await SeedUserAsync();
        var bia = await SeedUserAsync();

        var first = await RequestAsync(Command(ana, "key-1"));
        var second = await RequestAsync(Command(bia, "key-1"));

        Assert.Equal(RequestPhotoUploadOutcome.Created, second.Outcome);
        Assert.NotEqual(first.PhotoId, second.PhotoId);
    }

    [Fact]
    public async Task Reusing_a_key_with_a_different_body_is_rejected_and_changes_nothing()
    {
        var owner = await SeedUserAsync();
        var first = await RequestAsync(Command(owner, "key-1"));

        var reused = await RequestAsync(Command(owner, "key-1") with { SizeBytes = 9_999 });

        Assert.Equal(RequestPhotoUploadOutcome.KeyReusedWithDifferentRequest, reused.Outcome);
        Assert.Null(reused.Upload);
        var photo = Assert.Single(await PhotosOf(owner));
        Assert.Equal(first.PhotoId, photo.Id);
        Assert.Equal(2_000, photo.SizeBytes);
    }

    [Fact]
    public async Task Unknown_owner_is_rejected_and_nothing_is_written()
    {
        var ghost = Guid.CreateVersion7();

        var result = await RequestAsync(Command(ghost, "key-1"));

        Assert.Equal(RequestPhotoUploadOutcome.OwnerNotFound, result.Outcome);
        Assert.Null(result.Upload);
        Assert.Empty(await PhotosOf(ghost));
    }

    [Fact]
    public async Task Invalid_input_throws_before_touching_the_database()
    {
        var owner = await SeedUserAsync();

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => RequestAsync(Command(owner, "key-1") with { ContentType = "application/pdf" }));
        Assert.Empty(await PhotosOf(owner));
    }

    private static RequestPhotoUploadCommand Command(Guid owner, string key) =>
        new(owner, key, "sunset", null, "image/jpeg", 2_000);

    private async Task<RequestPhotoUploadResult> RequestAsync(RequestPhotoUploadCommand command) =>
        await _services.GetRequiredService<IRequestPhotoUpload>().ExecuteAsync(command, CancellationToken.None);

    private async Task<Guid> SeedUserAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstagramDbContext>();
        var user = User.Create("Ana", $"ana-{Guid.NewGuid():N}@example.com");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<List<Photo>> PhotosOf(Guid owner)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InstagramDbContext>()
            .Photos.AsNoTracking().Where(p => p.OwnerId == owner).ToListAsync();
    }

    private sealed class FakeSigner(TimeProvider time) : IUploadUrlSigner
    {
        public PresignedUpload SignPut(Photo photo) =>
            new(new Uri($"http://localhost:4566/photos-bucket/{photo.ObjectKey}?sig=fake"), time.GetUtcNow().AddMinutes(10));
    }
}
