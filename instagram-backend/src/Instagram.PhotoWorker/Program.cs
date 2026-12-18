using Instagram.Application;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Maintenance;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Messaging.Outbox;
using Instagram.Infrastructure.Persistence;
using Instagram.Infrastructure.Telemetry;
using Instagram.PhotoWorker.Messaging;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;

builder.AddInstagramTelemetry("instagram-photo-worker");

string Required(string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing configuration '{key}'.");

builder.Services
    .AddPersistence(configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Missing connection string 'Postgres'."))
    .AddApplication()
    .AddSqsClient(configuration)
    .AddPhotoHousekeepingJob()
    .AddOutboxRelay(new OutboxRelayOptions
    {
        QueueUrlsByType = new Dictionary<string, string>
        {
            [OutboxMessageTypes.PhotoUploaded] = Required("Sqs:FeedAggregatorQueueUrl"),
            [OutboxMessageTypes.FollowChanged] = Required("Sqs:FollowChangedQueueUrl"),
            [OutboxMessageTypes.BecameFamous] = Required("Sqs:BecameFamousQueueUrl"),
            [OutboxMessageTypes.BecameNormal] = Required("Sqs:BecameNormalQueueUrl"),
        },
    });

builder.Services.AddSingleton(new SqsConsumerOptions { QueueUrl = Required("Sqs:PhotoUploadedQueueUrl") });
builder.Services.AddHostedService<PhotoUploadWorkerConsumer>();

builder.Build().Run();
