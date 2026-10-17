using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pursuit.Infrastructure.Persistence.Configurations;

public sealed class NotificationDeliveryConfiguration : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> builder)
    {
        builder.ToTable("NotificationDeliveries");
        builder.HasKey(delivery => delivery.Id);
        builder.Property(delivery => delivery.RecipientKind).IsRequired().HasMaxLength(20);
        builder.Property(delivery => delivery.Status).IsRequired().HasMaxLength(20);
        builder.Property(delivery => delivery.LastError).HasMaxLength(100);
        builder.HasIndex(delivery => new { delivery.EventId, delivery.RecipientKind }).IsUnique();
    }
}
