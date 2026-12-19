using Instagram.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Instagram.Infrastructure.Persistence.Configurations;

public sealed class PhotoUploadRequestConfiguration : IEntityTypeConfiguration<PhotoUploadRequest>
{
    public void Configure(EntityTypeBuilder<PhotoUploadRequest> builder)
    {
        builder.ToTable("photo_upload_requests");

        // The unique (owner, key) pair is what makes concurrent duplicate requests safe.
        builder.HasKey(r => new { r.OwnerId, r.IdempotencyKey });
        builder.Property(r => r.IdempotencyKey).HasMaxLength(PhotoUploadRequest.MaxKeyLength);

        builder.HasOne<User>().WithMany().HasForeignKey(r => r.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Photo>().WithOne().HasForeignKey<PhotoUploadRequest>(r => r.PhotoId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => r.CreatedAt); // periodic cleanup of old keys
    }
}
