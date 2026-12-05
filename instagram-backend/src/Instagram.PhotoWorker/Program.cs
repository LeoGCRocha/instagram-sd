using Instagram.Application;
using Instagram.Infrastructure.Aws;
using Instagram.Infrastructure.Messaging;
using Instagram.Infrastructure.Persistence;
using Instagram.PhotoWorker.Messaging;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;

string Required(string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing configuration '{key}'.");

builder.Services
    .AddPersistence(configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Missing connection string 'Postgres'."))
    .AddApplication()
    .AddSqsClient(configuration)
    .AddPhotoUploadedPublisher(Required("Sqs:FeedAggregatorQueueUrl"));

builder.Services.AddSingleton(new SqsConsumerOptions { QueueUrl = Required("Sqs:PhotoUploadedQueueUrl") });
builder.Services.AddHostedService<PhotoUploadWorkerConsumer>();

builder.Build().Run();
