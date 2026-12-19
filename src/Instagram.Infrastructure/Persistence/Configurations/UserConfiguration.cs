using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Instagram.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever(); // uuidv7 comes from the domain
        builder.Property(u => u.Name).IsRequired();
        builder.Property(u => u.Email).IsRequired();
        builder.HasIndex(u => u.Email).IsUnique();
        builder.Property(u => u.FollowerCount).HasDefaultValue(0L);
        builder.Property(u => u.IsFamous).HasDefaultValue(false);
        builder.ToTable(t => t.HasCheckConstraint("ck_users_follower_count_not_negative", "follower_count >= 0"));
    }
}
