using System.Net;
using System.Text;
using System.Text.Json;
using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS.Model;

namespace Instagram.IntegrationTests.Aws;

/// <summary>
/// Proves the upload flow's emulator assumptions: a pre-signed PUT creates an object,
/// and S3 delivers an ObjectCreated event to SQS.
/// </summary>
public sealed class S3ToSqsNotificationTests : IClassFixture<FlociFixture>
{
    private readonly FlociFixture _aws;

    public S3ToSqsNotificationTests(FlociFixture aws) => _aws = aws;

    [Fact]
    public async Task Presigned_put_emits_object_created_event_to_sqs()
    {
        var (bucket, queueUrl) = await ProvisionAsync();
        const string key = "photos/2026/12/a photo.jpg"; // space: S3 event keys are URL-encoded

        var url = await PresignPutAsync(bucket, key);
        using var http = new HttpClient();
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes("fake-image-bytes"));
        content.Headers.ContentType = new("image/jpeg");

        var response = await http.PutAsync(url, content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var record = await WaitForObjectCreatedRecordAsync(queueUrl);
        Assert.StartsWith("ObjectCreated:", record.GetProperty("eventName").GetString());
        Assert.Equal(bucket, record.GetProperty("s3").GetProperty("bucket").GetProperty("name").GetString());
        Assert.Equal(
            Uri.EscapeDataString(key).Replace("%20", "+", StringComparison.Ordinal).Replace("%2F", "/", StringComparison.Ordinal),
            record.GetProperty("s3").GetProperty("object").GetProperty("key").GetString());
    }

    [Fact]
    public async Task Tampered_presigned_url_is_rejected()
    {
        var (bucket, _) = await ProvisionAsync();
        var url = await PresignPutAsync(bucket, "photos/tampered.jpg");
        var tampered = url.Replace("tampered.jpg", "other.jpg", StringComparison.Ordinal);

        using var http = new HttpClient();
        var response = await http.PutAsync(tampered, new ByteArrayContent([1, 2, 3]));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<(string Bucket, string QueueUrl)> ProvisionAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var bucket = $"photos-{suffix}";
        var queueName = $"photo-uploaded-{suffix}";

        var queueUrl = (await _aws.Sqs.CreateQueueAsync(queueName)).QueueUrl;
        var queueArn = (await _aws.Sqs.GetQueueAttributesAsync(queueUrl, ["QueueArn"])).QueueARN;

        await _aws.S3.PutBucketAsync(bucket);
        await _aws.S3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            QueueConfigurations =
            [
                new QueueConfiguration { Queue = queueArn, Events = [EventType.ObjectCreatedAll] },
            ],
        });

        return (bucket, queueUrl);
    }

    private async Task<string> PresignPutAsync(string bucket, string key) =>
        await _aws.S3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            Protocol = Protocol.HTTP, // the SDK presigns https by default, even with an http ServiceURL
            ContentType = "image/jpeg",
            Expires = DateTime.UtcNow.AddMinutes(5),
        });

    /// <summary>Skips the emulator's s3:TestEvent (no Records array) and returns the first real record.</summary>
    private async Task<JsonElement> WaitForObjectCreatedRecordAsync(string queueUrl)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (true)
        {
            var received = await _aws.Sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 2, MaxNumberOfMessages = 10 },
                timeout.Token);

            foreach (var message in received.Messages ?? [])
            {
                using var doc = JsonDocument.Parse(message.Body);
                if (doc.RootElement.TryGetProperty("Records", out var records) && records.GetArrayLength() > 0)
                {
                    return records[0].Clone();
                }
            }
        }
    }
}
