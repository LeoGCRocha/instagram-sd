using System.Collections.Concurrent;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Instagram.Infrastructure.Messaging;
using Instagram.IntegrationTests.Aws;
using Microsoft.Extensions.Logging.Abstractions;

namespace Instagram.IntegrationTests.Messaging;

public sealed class SqsConsumerTests : IClassFixture<FlociFixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);
    private readonly FlociFixture _aws;

    public SqsConsumerTests(FlociFixture aws) => _aws = aws;

    [Fact]
    public async Task Handled_messages_are_deleted_and_each_body_is_seen()
    {
        var (queueUrl, _) = await CreateQueueWithDlqAsync(maxReceiveCount: 5);
        var sent = Enumerable.Range(0, 25).Select(i => $"msg-{i}").ToList();
        await SendAsync(queueUrl, sent);
        var seen = new ConcurrentDictionary<string, byte>();

        await using var consumer = await StartAsync(queueUrl, m =>
        {
            seen[m.Body] = 0;
            return Task.CompletedTask;
        });

        await WaitUntilAsync(() => Task.FromResult(seen.Count == sent.Count));
        await WaitUntilAsync(async () => await CountAsync(queueUrl) == 0);

        Assert.Equal(sent.Order(), seen.Keys.Order());
    }

    [Fact]
    public async Task Failing_message_goes_to_dlq_after_max_receives_without_blocking_the_rest()
    {
        var (queueUrl, dlqUrl) = await CreateQueueWithDlqAsync(maxReceiveCount: 2);
        await SendAsync(queueUrl, ["ok-1", "poison", "ok-2"]);
        var handled = new ConcurrentBag<string>();
        var poisonAttempts = 0;

        await using var consumer = await StartAsync(queueUrl, m =>
        {
            if (m.Body == "poison")
            {
                Interlocked.Increment(ref poisonAttempts);
                throw new InvalidOperationException("boom");
            }

            handled.Add(m.Body);
            return Task.CompletedTask;
        });

        var dead = await WaitForMessageAsync(dlqUrl);

        Assert.Equal("poison", dead.Body);
        Assert.Equal(["ok-1", "ok-2"], handled.Order());
        Assert.InRange(poisonAttempts, 2, 3);
        await WaitUntilAsync(async () => await CountAsync(queueUrl) == 0);
    }

    private async Task<(string QueueUrl, string DlqUrl)> CreateQueueWithDlqAsync(int maxReceiveCount)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var dlqUrl = (await _aws.Sqs.CreateQueueAsync($"dlq-{suffix}")).QueueUrl;
        var dlqArn = (await _aws.Sqs.GetQueueAttributesAsync(dlqUrl, ["QueueArn"])).QueueARN;

        var redrive = JsonSerializer.Serialize(new
        {
            deadLetterTargetArn = dlqArn,
            maxReceiveCount = maxReceiveCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

        var queueUrl = (await _aws.Sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = $"queue-{suffix}",
            Attributes = new Dictionary<string, string>
            {
                ["VisibilityTimeout"] = "3",
                ["RedrivePolicy"] = redrive,
            },
        })).QueueUrl;

        return (queueUrl, dlqUrl);
    }

    private async Task SendAsync(string queueUrl, IReadOnlyList<string> bodies)
    {
        foreach (var chunk in bodies.Chunk(10))
        {
            await _aws.Sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = queueUrl,
                Entries = chunk.Select((body, i) => new SendMessageBatchRequestEntry { Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture), MessageBody = body }).ToList(),
            });
        }
    }

    private async Task<RunningConsumer> StartAsync(string queueUrl, Func<Message, Task> handler)
    {
        var consumer = new TestConsumer(_aws.Sqs, new SqsConsumerOptions
        {
            QueueUrl = queueUrl,
            WaitTimeSeconds = 1,
            Pollers = 2,
            RetryBaseDelay = TimeSpan.FromSeconds(1),
        }, handler);

        await consumer.StartAsync(CancellationToken.None);
        return new RunningConsumer(consumer);
    }

    private async Task<int> CountAsync(string queueUrl)
    {
        var attrs = (await _aws.Sqs.GetQueueAttributesAsync(
            queueUrl, ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"])).Attributes;

        return attrs.Values.Sum(v => int.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task<Message> WaitForMessageAsync(string queueUrl)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (true)
        {
            var response = await _aws.Sqs.ReceiveMessageAsync(
                new ReceiveMessageRequest { QueueUrl = queueUrl, WaitTimeSeconds = 2 }, cts.Token);

            if (response.Messages is { Count: > 0 } messages)
            {
                return messages[0];
            }
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!await condition())
        {
            await Task.Delay(250, cts.Token);
        }
    }

    private sealed class TestConsumer(IAmazonSQS sqs, SqsConsumerOptions options, Func<Message, Task> handler)
        : SqsConsumer(sqs, options, NullLogger.Instance)
    {
        protected override Task HandleAsync(Message message, CancellationToken cancellationToken) => handler(message);
    }

    private sealed class RunningConsumer(TestConsumer consumer) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await consumer.StopAsync(CancellationToken.None);
            consumer.Dispose();
        }
    }
}
