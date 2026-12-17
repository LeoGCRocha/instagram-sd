namespace Instagram.Application.Feeds;

public interface IFamousFeedRefil
{
    public Task<bool> RefilFeedAsync(Guid accountId, CancellationToken cts);
}
