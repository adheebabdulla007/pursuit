using Microsoft.EntityFrameworkCore;
using Pursuit.Application.Messages;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.Infrastructure.Messaging;

public sealed class EmailDeliveryException(string errorType, Exception innerException)
    : Exception("Email delivery failed after durable failure recording.", innerException)
{
    public string ErrorType { get; } = errorType;
}

public sealed class DeliveryLeaseUnavailableException()
    : Exception("A different worker currently owns this notification delivery.");

public sealed class ApplicationEmailDeliveryProcessor(AppDbContext db, IEmailSender sender)
{
    public async Task ProcessAsync(ApplicationSubmittedMessage message, CancellationToken cancellationToken)
    {
        if (message.EventId == Guid.Empty)
            throw new InvalidDataException("Notification event identifier is missing.");

        EmailDeliveryException? deliveryFailure = null;
        try
        {
            await DeliverAsync(message.EventId, "Employer", message.EmployerEmail,
                $"New application for {message.JobTitle}",
                $"{message.ApplicantName} applied for {message.JobTitle} at {message.CompanyName}.",
                cancellationToken);
        }
        catch (EmailDeliveryException ex)
        {
            deliveryFailure = ex;
        }

        try
        {
            await DeliverAsync(message.EventId, "Applicant", message.ApplicantEmail,
                $"Application received: {message.JobTitle}",
                $"Your application for {message.JobTitle} at {message.CompanyName} has been received.",
                cancellationToken);
        }
        catch (EmailDeliveryException ex)
        {
            deliveryFailure ??= ex;
        }

        if (deliveryFailure is not null) throw deliveryFailure;
    }

    private async Task DeliverAsync(Guid eventId, string kind, string recipient,
        string subject, string body, CancellationToken cancellationToken)
    {
        var recordId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO dbo.NotificationDeliveries
                (Id, EventId, RecipientKind, Status, AttemptCount, CreatedAtUtc, UpdatedAtUtc)
            SELECT {recordId}, {eventId}, {kind}, 'Pending', 0, {now}, {now}
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.NotificationDeliveries WITH (UPDLOCK, HOLDLOCK)
                WHERE EventId = {eventId} AND RecipientKind = {kind})
            """, cancellationToken);

        var current = await db.NotificationDeliveries.AsNoTracking()
            .SingleAsync(item => item.EventId == eventId && item.RecipientKind == kind,
                cancellationToken);
        if (current.Status == "Sent") return;

        var leaseOwner = Guid.NewGuid();
        // The SMTP transport has a 90-second total deadline. Leave ample time
        // for SQL result recording before another worker may reclaim the lease.
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.NotificationDeliveries
            SET LeaseOwner = {leaseOwner}, LeaseExpiresAtUtc = DATEADD(MINUTE, 5, SYSUTCDATETIME()),
                AttemptCount = AttemptCount + 1, Status = 'Pending', LastError = NULL,
                UpdatedAtUtc = SYSUTCDATETIME()
            WHERE EventId = {eventId} AND RecipientKind = {kind} AND Status <> 'Sent'
              AND (LeaseExpiresAtUtc IS NULL OR LeaseExpiresAtUtc < SYSUTCDATETIME())
            """, cancellationToken);
        if (claimed == 0) throw new DeliveryLeaseUnavailableException();

        if (string.IsNullOrWhiteSpace(recipient))
        {
            await RecordResultAsync(eventId, kind, leaseOwner, "Failed", "MissingRecipient",
                cancellationToken);
            return;
        }

        try
        {
            await sender.SendAsync(recipient, subject, body, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await RecordResultAsync(eventId, kind, leaseOwner, "Failed", ex.GetType().Name,
                cancellationToken);
            throw new EmailDeliveryException(ex.GetType().Name, ex);
        }

        await RecordResultAsync(eventId, kind, leaseOwner, "Sent", null, CancellationToken.None);
    }

    private async Task RecordResultAsync(Guid eventId, string kind, Guid leaseOwner,
        string status, string? error, CancellationToken cancellationToken)
    {
        var written = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.NotificationDeliveries
            SET Status = {status}, LastError = {error}, UpdatedAtUtc = SYSUTCDATETIME(),
                SentAtUtc = CASE WHEN {status} = 'Sent' THEN SYSUTCDATETIME() ELSE SentAtUtc END,
                LeaseOwner = NULL, LeaseExpiresAtUtc = NULL
            WHERE EventId = {eventId} AND RecipientKind = {kind} AND LeaseOwner = {leaseOwner}
            """, cancellationToken);
        if (written != 1)
            throw new InvalidOperationException("Notification delivery lease was lost before result recording.");
    }
}
