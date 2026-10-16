using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pursuit.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.EventType).IsRequired().HasMaxLength(100);
        builder.Property(message => message.Payload).IsRequired();
        builder.Property(message => message.LeaseOwner).HasMaxLength(100);
        builder.Property(message => message.LastError).HasMaxLength(500);
        builder.HasIndex(message => new { message.DeliveredAtUtc, message.NextAttemptAtUtc });
    }
}
