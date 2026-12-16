using Amazon.SQS;
using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Application;
using Instagram.FeedWorker.Messaging;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Persistence;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;

string Required(string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing configuration '{key}'.");

builder.Services
    .AddPersistence(configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Missing connection string 'Postgres'."))
    .AddRedis(configuration.GetConnectionString("Redis")
        ?? throw new InvalidOperationException("Missing connection string 'Redis'."))
    .AddFeedFanOut()
    .AddFollowChangedHandler()
    .AddFamousBackfill()
    .AddFamousRevert()
    .AddFamousFlagCache()
    .AddSqsClient(configuration);

// Two consumers, two queues: each gets its own options.
builder.Services.AddHostedService(sp => new FeedAggregatorConsumer(
    sp.GetRequiredService<IAmazonSQS>(),
    new SqsConsumerOptions { QueueUrl = Required("Sqs:FeedAggregatorQueueUrl") },
    sp.GetRequiredService<ILogger<FeedAggregatorConsumer>>(),
    sp.GetRequiredService<IFeedWindows>(),
    sp.GetRequiredService<IFamousAccountReader>(),
    sp.GetRequiredService<IFanOutToFollowers>()));
builder.Services.AddHostedService(sp => new FollowChangedConsumer(
    sp.GetRequiredService<IAmazonSQS>(),
    new SqsConsumerOptions { QueueUrl = Required("Sqs:FollowChangedQueueUrl") },
    sp.GetRequiredService<ILogger<FollowChangedConsumer>>(),
    sp.GetRequiredService<IHandleFollowChanged>()));
builder.Services.AddHostedService(sp => new BecameFamousConsumer(
    sp.GetRequiredService<IAmazonSQS>(),
    new SqsConsumerOptions { QueueUrl = Required("Sqs:BecameFamousQueueUrl") },
    sp.GetRequiredService<ILogger<BecameFamousConsumer>>(),
    sp.GetRequiredService<IBackfillFamousFollowing>()));

builder.Services.AddHostedService(sp => new BecameNormalConsumer(
    sp.GetRequiredService<IAmazonSQS>(),
    new SqsConsumerOptions { QueueUrl = Required("Sqs:BecameNormalQueueUrl") },
    sp.GetRequiredService<ILogger<BecameNormalConsumer>>(),
    sp.GetRequiredService<IRevertFamousFollowing>()));

builder.Build().Run();