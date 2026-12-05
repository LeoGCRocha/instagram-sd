using System.Text.Json;
using Amazon.SQS.Model;
using Instagram.Application.Photos;
using Instagram.Infrastructure.Messaging;
using Instagram.IntegrationTests.Aws;

namespace Instagram.IntegrationTests.Messaging;

public sealed class SqsPhotoUploadedPublisherTests : IClassFixture<FlociFixture>
{
    private readonly FlociFixture _aws;

    public SqsPhotoUploadedPublisherTests(FlociFixture aws) => _aws = aws;

    [Fact]
    public async Task Published_event_arrives_on_the_queue_with_the_agreed_json_contract()
    {
        var queueUrl = (await _aws.Sqs.CreateQueueAsync($"feed-aggregator-{Guid.NewGuid():N}")).QueueUrl;
        var publisher = new SqsPhotoUploadedPublisher(_aws.Sqs, new PhotoUploadedPublisherOptions(queueUrl));
        var message = new PhotoUploaded(Guid.CreateVersion7(), Guid.CreateVersion7(), new DateTimeOffset(2026, 12, 5, 1, 18, 24, TimeSpan.Zero));

        await publisher.PublishAsync(message, CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var received = await _aws.Sqs.ReceiveMessageAsync(
            new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 5 }, cts.Token);
        var body = Assert.Single(received.Messages).Body;

        Assert.Equal(message, JsonSerializer.Deserialize(body, PhotoUploadedJsonContext.Default.PhotoUploaded));
        Assert.Contains("\"photoId\"", body, StringComparison.Ordinal);
        Assert.Contains("\"ownerId\"", body, StringComparison.Ordinal);
        Assert.Contains("\"createdAt\"", body, StringComparison.Ordinal);
    }
}
