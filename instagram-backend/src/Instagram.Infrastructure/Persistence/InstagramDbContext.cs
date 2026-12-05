using Instagram.Domain;
using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Instagram.Infrastructure.Persistence;

public sealed class InstagramDbContext(DbContextOptions<InstagramDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<UserFollow> UserFollows => Set<UserFollow>();
    public DbSet<PhotoUploadRequest> PhotoUploadRequests => Set<PhotoUploadRequest>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("pg_trgm"); // title search (GIN trigram index) // TODO: entender isso aqui...
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InstagramDbContext).Assembly);
    }
}
