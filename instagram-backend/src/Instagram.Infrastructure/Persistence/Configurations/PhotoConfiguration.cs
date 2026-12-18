using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Instagram.Infrastructure.Persistence.Configurations;

public sealed class PhotoConfiguration : IEntityTypeConfiguration<Photo>
{
    public void Configure(EntityTypeBuilder<Photo> builder)
    {
        builder.ToTable("photos", t =>
        {
            t.HasCheckConstraint("ck_photos_size_positive", "size_bytes > 0");
            t.HasCheckConstraint("ck_photos_status", "status IN ('Pending', 'Uploaded', 'Error')");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Title).IsRequired().HasMaxLength(PhotoLimits.MaxTitleLength);
        builder.Property(p => p.Description).HasMaxLength(PhotoLimits.MaxDescriptionLength);
        builder.Property(p => p.ObjectKey).IsRequired().HasMaxLength(200);
        builder.Property(p => p.ContentType).IsRequired().HasMaxLength(50);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);

        builder.HasOne<User>().WithMany().HasForeignKey(p => p.OwnerId).OnDelete(DeleteBehavior.Restrict);

        // S3 event key -> photo lookup, and a guard against two photos sharing an object.
        builder.HasIndex(p => p.ObjectKey).IsUnique();

        // Recent uploaded photos of one account, newest first: famous refill and the feed's keyset fallback.
        builder.HasIndex(p => new { p.OwnerId, p.CreatedAt, p.Id })
            .IsDescending(false, true, true)
            .HasFilter("status = 'Uploaded'");

        // Housekeeping sweep of abandoned uploads: tiny, because it holds only the photos still waiting for their bytes.
        builder.HasIndex(p => p.CreatedAt).HasDatabaseName("ix_photos_created_at_pending").HasFilter("status = 'Pending'");

        // GET /photos?title= (substring and similarity search).
        builder.HasIndex(p => p.Title).HasMethod("gin").HasOperators("gin_trgm_ops");
    }
}
