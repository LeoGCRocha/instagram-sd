using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Instagram.Infrastructure.Persistence.Configurations;

public sealed class UserFollowConfiguration : IEntityTypeConfiguration<UserFollow>
{
    public void Configure(EntityTypeBuilder<UserFollow> builder)
    {
        builder.ToTable("user_follows", t => t.HasCheckConstraint("ck_user_follows_not_self", "follower_id <> following_id"));

        // The composite key is the unique (followerId, followingId) constraint of the design.
        builder.HasKey(f => new { f.FollowerId, f.FollowingId });

        builder.HasOne<User>().WithMany().HasForeignKey(f => f.FollowerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(f => f.FollowingId).OnDelete(DeleteBehavior.Restrict);

        // Fan-out: list the followers of an account, keyset-paged by follower id.
        builder.HasIndex(f => new { f.FollowingId, f.FollowerId });
    }
}
