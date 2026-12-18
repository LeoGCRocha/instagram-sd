using Amazon.SQS;
using Instagram.Application.Feeds;
using Instagram.Application.Follows;
using Instagram.Application;
using Instagram.FeedWorker.Messaging;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Caching;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Persistence;
using Instagram.Infrastructure.Telemetry;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;

builder.AddInstagramTelemetry("instagram-feed-worker");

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

// One consumer per queue; each gets its own options and its handler from the container.
builder.Services
    .AddSqsConsumer<FeedAggregatorConsumer>(Required("Sqs:FeedAggregatorQueueUrl"))
    .AddSqsConsumer<FollowChangedConsumer>(Required("Sqs:FollowChangedQueueUrl"))
    .AddSqsConsumer<BecameFamousConsumer>(Required("Sqs:BecameFamousQueueUrl"))
    .AddSqsConsumer<BecameNormalConsumer>(Required("Sqs:BecameNormalQueueUrl"));

builder.Build().Run();