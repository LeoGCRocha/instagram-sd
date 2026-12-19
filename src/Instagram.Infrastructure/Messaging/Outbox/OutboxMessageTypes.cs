namespace Instagram.Infrastructure.Messaging.Outbox;

public static class OutboxMessageTypes
{
    public const string PhotoUploaded = "PhotoUploaded";
    public const string FollowChanged = "FollowChanged";
    public const string BecameFamous = "BecameFamous";
    public const string BecameNormal = "BecameNormal";
}
