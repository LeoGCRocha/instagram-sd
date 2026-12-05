using System.Collections.Concurrent;
using Instagram.Application.Photos;

namespace Instagram.IntegrationTests.Photos;

/// <summary>Test double that records published events and can fail on demand.</summary>
public sealed class RecordingPublisher : IPhotoUploadedPublisher
{
    private readonly ConcurrentQueue<PhotoUploaded> _published = new();

    public IReadOnlyCollection<PhotoUploaded> Published => _published;

    /// <summary>When set, the next publish throws once, like a broker outage.</summary>
    public bool FailNext { get; set; }

    public Task PublishAsync(PhotoUploaded message, CancellationToken cancellationToken)
    {
        if (FailNext)
        {
            FailNext = false;
            throw new InvalidOperationException("Simulated publish failure.");
        }

        _published.Enqueue(message);
        return Task.CompletedTask;
    }
}
