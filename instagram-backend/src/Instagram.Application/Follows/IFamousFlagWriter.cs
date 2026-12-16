namespace Instagram.Application.Follows;

/// <summary>Writes the <c>famousFlag:{id}</c> cache (Postgres <c>users.is_famous</c> stays the source of truth).</summary>
public interface IFamousFlagWriter
{
    Task MarkFamousAsync(Guid accountId, CancellationToken cancellationToken);

    Task MarkNormalAsync(Guid accountId, CancellationToken cancellationToken);
}
