namespace Instagram.Infrastructure.Messaging;

/// <param name="QueueUrl">The feed-aggregator queue that receives PhotoUploaded events.</param>
public sealed record PhotoUploadedPublisherOptions(string QueueUrl);
