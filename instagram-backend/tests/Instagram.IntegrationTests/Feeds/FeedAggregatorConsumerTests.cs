using System.Globalization;
using System.Text.Json;
using Amazon.SQS.Model;
using Instagram.Application;
using Instagram.Application.Feeds;
using Instagram.Application.Photos;
using Instagram.FeedWorker.Messaging;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Persistence;
using Instagram.IntegrationTests.Aws;
using Instagram.IntegrationTests.Caching;
using Instagram.IntegrationTests.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Instagram.IntegrationTests.Feeds;

/// <summary>The real consumer: PhotoUploaded events on a real SQS queue (floci) become feed writes in real Redis.</summary>
public sealed class FeedAggregatorConsumerTests
    : IClassFixture<FlociFixture>, IClassFixture<PostgresFixture>, IClassFixture<RedisFixture>, IAsyncLifetime, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);

    private readonly FlociFixture _aws;
    private readonly ServiceProvider _services;
    private readonly IDbContextFactory<InstagramDbContext> _contexts;
    private readonly IDatabase _redis;
    private FeedAggregatorConsumer? _consumer;
    private string _queueUrl = null!;
    private string _dlqUrl = null!;

    public FeedAggregatorConsumerTests(FlociFixture aws, PostgresFixture postgres, RedisFixture redis)
    {
        _aws = aws;
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(aws.Sqs)
            .AddPersistence(postgres.ConnectionString)
            .AddRedis(redis.ConnectionString)
            .AddFeedFanOut()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _contexts = _services.GetRequiredService<IDbContextFactory<InstagramDbContext>>();
        _redis = _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
    }

    public async Task InitializeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        _dlqUrl = (await _aws.Sqs.CreateQueueAsync($"dlq-{suffix}")).QueueUrl;
        var dlqArn = (await _aws.Sqs.GetQueueAttributesAsync(_dlqUrl, ["QueueArn"])).QueueARN;
        var redrive = JsonSerializer.Serialize(new { deadLetterTargetArn = dlqArn, maxReceiveCount = "2" });

        _queueUrl = (await _aws.Sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"feed-aggregator-{suffix}",
            Attributes = new Dictionary<string, string> { ["VisibilityTimeout"] = "3", ["RedrivePolicy"] = redrive },
        })).QueueUrl;

        _consumer = new FeedAggregatorConsumer(
            _aws.Sqs,
            new SqsConsumerOptions { QueueUrl = _queueUrl, WaitTimeSeconds = 1, RetryBaseDelay = TimeSpan.FromSeconds(1) },
            NullLogger<FeedAggregatorConsumer>.Instance,
            _services.GetRequiredService<IHandlePhotoUploaded>());
        await _consumer.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_consumer is not null)
        {
            await _consumer.StopAsync(CancellationToken.None);
        }

        await _services.DisposeAsync();
    }

    public void Dispose() => _consumer?.Dispose();

    [Fact]
    public async Task A_photo_uploaded_event_reaches_the_active_followers_feeds_and_is_acked()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 5);
        var active = seeded.FollowerIds.Take(3).ToList();
        foreach (var follower in active)
        {
            await _redis.SortedSetAddAsync(RedisKeys.Feed(follower), "seed", 0);
        }

        var photo = new PhotoUploaded(Guid.CreateVersion7(), seeded.AccountId, DateTimeOffset.UtcNow);
        await _aws.Sqs.SendMessageAsync(
            _queueUrl, JsonSerializer.Serialize(photo, PhotoUploadedJsonContext.Default.PhotoUploaded));

        await WaitUntilAsync(async () =>
        {
            foreach (var follower in active)
            {
                if (await _redis.SortedSetScoreAsync(RedisKeys.Feed(follower), photo.PhotoId.ToString()) is null)
                {
                    return false;
                }
            }

            return true;
        });
        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);

        Assert.Equal(0, await CountAsync(_dlqUrl));
        foreach (var inactive in seeded.FollowerIds.Skip(3))
        {
            Assert.False(await _redis.KeyExistsAsync(RedisKeys.Feed(inactive)));
        }
    }

    [Fact]
    public async Task A_photo_from_a_famous_account_writes_only_its_window_and_not_the_followers_feeds()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 3);
        await using (var db = await _contexts.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE users SET is_famous = true WHERE id = {seeded.AccountId}");
        }

        foreach (var follower in seeded.FollowerIds)
        {
            await _redis.SortedSetAddAsync(RedisKeys.Feed(follower), "seed", 0);
        }

        await _redis.SortedSetAddAsync(RedisKeys.FamousPosts(seeded.AccountId), "seed", 0);

        var photo = new PhotoUploaded(Guid.CreateVersion7(), seeded.AccountId, DateTimeOffset.UtcNow);
        await _aws.Sqs.SendMessageAsync(
            _queueUrl, JsonSerializer.Serialize(photo, PhotoUploadedJsonContext.Default.PhotoUploaded));

        await WaitUntilAsync(async () =>
            await _redis.SortedSetScoreAsync(RedisKeys.FamousPosts(seeded.AccountId), photo.PhotoId.ToString()) is not null);
        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);

        foreach (var follower in seeded.FollowerIds)
        {
            Assert.Null(await _redis.SortedSetScoreAsync(RedisKeys.Feed(follower), photo.PhotoId.ToString()));
        }
    }

    [Fact]
    public async Task A_photo_from_a_famous_account_with_a_cold_window_creates_nothing()
    {
        var seeded = await FollowGraph.SeedAsync(_contexts, 2);
        await using (var db = await _contexts.CreateDbContextAsync())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE users SET is_famous = true WHERE id = {seeded.AccountId}");
        }

        var photo = new PhotoUploaded(Guid.CreateVersion7(), seeded.AccountId, DateTimeOffset.UtcNow);
        await _aws.Sqs.SendMessageAsync(
            _queueUrl, JsonSerializer.Serialize(photo, PhotoUploadedJsonContext.Default.PhotoUploaded));

        await WaitUntilAsync(async () => await CountAsync(_queueUrl) == 0);

        Assert.False(await _redis.KeyExistsAsync(RedisKeys.FamousPosts(seeded.AccountId)));
        Assert.Equal(0, await CountAsync(_dlqUrl));
    }

    [Fact]
    public async Task A_message_that_is_not_a_photo_uploaded_event_ends_in_the_dlq()
    {
        await _aws.Sqs.SendMessageAsync(_queueUrl, "this is not json");

        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            var response = await _aws.Sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest { QueueUrl = _dlqUrl, WaitTimeSeconds = 2 }, cts.Token);
            if (response.Messages is { Count: > 0 } messages)
            {
                Assert.Equal("this is not json", messages[0].Body);
                return;
            }
        }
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
