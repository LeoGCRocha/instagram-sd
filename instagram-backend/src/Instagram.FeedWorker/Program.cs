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
    .AddSqsClient(configuration);

builder.Services.AddSingleton(new SqsConsumerOptions { QueueUrl = Required("Sqs:FeedAggregatorQueueUrl") });
builder.Services.AddHostedService<FeedAggregatorConsumer>();

builder.Build().Run();
