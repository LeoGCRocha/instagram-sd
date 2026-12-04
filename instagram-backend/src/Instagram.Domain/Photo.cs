namespace Instagram.Domain;

public sealed class Photo
{
    private Guid Id { get; init; }
    public string Title { get; private set; } = null!;
    public string Description { get; private set; } = null!;
    public string ObjectKey { get; private set; } = null!;
    public PhotoStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    // <TODO> Pensar melhor esta parte
    public Guid OwnerId { get; private set; }
}

public enum PhotoStatus
{
    Pending = 0,
    Upload = 1,
    Error = 2
}
