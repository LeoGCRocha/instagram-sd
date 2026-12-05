using System.Globalization;
using System.Text.Json;
using Amazon.SQS.Model;
using Instagram.Application;
using Instagram.Application.Photos;
using Instagram.Domain;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Aws;
using Instagram.PhotoWorker.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Instagram.IntegrationTests.Photos;

/// <summary>The real consumer, reading real SQS messages (floci) and writing to real Postgres.</summary>
public sealed class PhotoUploadConsumerTests : IClassFixture<FlociFixture>, IClassFixture<PostgresFixture>, IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);

    private readonly FlociFixture _aws;
    private readonly PostgresFixture _postgres;
    private ServiceProvider _services = null!;
    private PhotoUploadWorkerConsumer? _consumer;
    private OutboxRelay? _relay;
    private string _queueUrl = null!;
    private string _dlqUrl = null!;
    private string _feedUrl = null!;

    public PhotoUploadConsumerTests(FlociFixture aws, PostgresFixture postgres)
    {
        _aws = aws;
        _postgres = postgres;
    }

    public async Task InitializeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        _dlqUrl = (await _aws.Sqs.CreateQueueAsync($"dlq-{suffix}")).QueueUrl;
        var dlqArn = (await _aws.Sqs.GetQueueAttributesAsync(_dlqUrl, ["QueueArn"])).QueueARN;
        var redrive = JsonSerializer.Serialize(new { deadLetterTargetArn = dlqArn, maxReceiveCount = "2" });

        _queueUrl = (await _aws.Sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"photo-uploaded-{suffix}",
            Attributes = new Dictionary<string, string> { ["VisibilityTimeout"] = "3", ["RedrivePolicy"] = redrive },
        })).QueueUrl;

        _feedUrl = (await _aws.Sqs.CreateQueueAsync($"feed-aggregator-{suffix}")).QueueUrl;

        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(_aws.Sqs)
            .AddPersistence(_postgres.ConnectionString)
            .AddApplication()
            .AddOutboxRelay(new OutboxRelayOptions
            {
                QueueUrlsByType = new Dictionary<string, string> { [OutboxMessageTypes.PhotoUploaded] = _feedUrl },
                PollInterval = TimeSpan.FromMilliseconds(100),
            })
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        _consumer = new PhotoUploadWorkerConsumer(
            _aws.Sqs,
            new SqsConsumerOptions { QueueUrl = _queueUrl, WaitTimeSeconds = 1, RetryBaseDelay = TimeSpan.FromSeconds(1) },
            NullLogger<PhotoUploadWorkerConsumer>.Instance,
            _services.GetRequiredService<IConfirmPhotoUpload>());
        await _consumer.StartAsync(CancellationToken.None);

        // The relay is what moves the recorded PhotoUploaded events to the feed-aggregator queue.
        _relay = _services.GetServices<IHostedService>().OfType<OutboxRelay>().Single();
        await _relay.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_consumer is not null)
        {
            await _consumer.StopAsync(CancellationToken.None);
        }

        if (_relay is not null)
        {
            await _relay.StopAsync(CancellationToken.None);
        }

        await _services.DisposeAsync();
    }

    public void Dispose()
    {
        _consumer?.Dispose();
        _relay?.Dispose();
    }

    [Fact]
    public async Task S3_event_for_a_matching_upload_confirms_the_photo_and_acks_the_message()
    {
        var photo = await SeedPendingPhotoAsync(size: 1_234);

        await SendAsync(S3Event(photo.ObjectKey, 1_234));

        await WaitUntilAsync(async () => (await LoadAsync(photo.Id)).Status == PhotoStatus.Uploaded);
        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);
        Assert.Equal(0, await CountAsync(_dlqUrl));

        var announced = await ReceiveFeedEventAsync();
        Assert.Equal(photo.Id, announced.PhotoId);
        Assert.Equal(photo.OwnerId, announced.OwnerId);
    }

    [Fact]
    public async Task S3_test_event_is_acked_without_touching_the_dlq()
    {
        await SendAsync("""{"Service":"Amazon S3","Event":"s3:TestEvent","Bucket":"instagram-photos"}""");

        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);
        Assert.Equal(0, await CountAsync(_dlqUrl));
    }

    [Fact]
    public async Task Size_mismatch_marks_the_photo_failed_and_acks_the_message()
    {
        var photo = await SeedPendingPhotoAsync(size: 1_234);

        await SendAsync(S3Event(photo.ObjectKey, 99));

        await WaitUntilAsync(async () => (await LoadAsync(photo.Id)).Status == PhotoStatus.Error);
        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);
        Assert.Equal(0, await CountAsync(_dlqUrl));
        Assert.Equal(0, await CountAsync(_feedUrl)); // a rejected upload is never announced
    }

    [Fact]
    public async Task Unknown_object_key_ends_in_the_dlq_after_the_retries()
    {
        var key = $"photos/{Guid.NewGuid()}/{Guid.NewGuid()}";

        await SendAsync(S3Event(key, 1));

        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            var response = await _aws.Sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest { QueueUrl = _dlqUrl, WaitTimeSeconds = 2 }, cts.Token);
            if (response.Messages is { Count: > 0 } messages)
            {
                Assert.Contains(key, messages[0].Body, StringComparison.Ordinal);
                return;
            }
        }
    }

    private async Task<PhotoUploaded> ReceiveFeedEventAsync()
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            var response = await _aws.Sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest { QueueUrl = _feedUrl, WaitTimeSeconds = 2 }, cts.Token);
            if (response.Messages is { Count: > 0 } messages)
            {
                return JsonSerializer.Deserialize(messages[0].Body, PhotoUploadedJsonContext.Default.PhotoUploaded)!;
            }
        }
    }

    private static string S3Event(string key, long size) => JsonSerializer.Serialize(new
    {
        Records = new[]
        {
            new
            {
                eventName = "ObjectCreated:Put",
                eventTime = "2026-12-05T01:18:24.234Z",
                s3 = new
                {
                    bucket = new { name = "instagram-photos" },
                    @object = new { key, size, eTag = "b1946ac92492d2347c6235b4d2611184" },
                },
            },
        },
    });

    private async Task SendAsync(string body) => await _aws.Sqs.SendMessageAsync(_queueUrl, body);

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

    private async Task<int> CountAsync(string queueUrl)
    {
        var attrs = (await _aws.Sqs.GetQueueAttributesAsync(
            queueUrl, ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"])).Attributes;
        return attrs.Values.Sum(v => int.Parse(v, CultureInfo.InvariantCulture));
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!await condition())
        {
            await Task.Delay(250, cts.Token);
        }
    }
}
