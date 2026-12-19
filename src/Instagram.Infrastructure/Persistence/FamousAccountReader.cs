using Instagram.Application.Follows;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

/// <summary>Primary-key lookup of <c>users.is_famous</c>; an unknown account is not famous.</summary>
public sealed class FamousAccountReader(IDbContextFactory<InstagramDbContext> contexts) : IFamousAccountReader, IFamousAccountSource
{
    public async Task<bool> IsFamousAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        return await db.Set<Domain.User>().AnyAsync(u => u.Id == accountId && u.IsFamous, cancellationToken);
    }
}
