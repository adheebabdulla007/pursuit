namespace Pursuit.Infrastructure.Persistence;

public sealed class NotificationDelivery
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public string RecipientKind { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public int AttemptCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public string? LastError { get; set; }
    public Guid? LeaseOwner { get; set; }
    public DateTime? LeaseExpiresAtUtc { get; set; }
}
