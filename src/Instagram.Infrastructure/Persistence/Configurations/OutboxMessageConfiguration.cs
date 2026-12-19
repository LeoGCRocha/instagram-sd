using Instagram.Infrastructure.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Instagram.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Type).IsRequired().HasMaxLength(100);
        builder.Property(m => m.Payload).IsRequired();
        builder.Property(m => m.TraceParent).HasMaxLength(55); // a W3C traceparent is exactly 55 characters

        // The relay's poll: only unprocessed rows, oldest first. Tiny, because processed rows leave the index.
        builder.HasIndex(m => new { m.CreatedAt, m.Id }).HasFilter("processed_at IS NULL");

        // Cleanup of old processed rows.
        builder.HasIndex(m => m.ProcessedAt).HasFilter("processed_at IS NOT NULL");
    }
}
