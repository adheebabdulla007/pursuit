using Microsoft.EntityFrameworkCore;
using Pursuit.Application.Messages;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.Infrastructure.Messaging;

public sealed class ApplicationEmailDeliveryProcessor(AppDbContext db, IEmailSender sender)
{
    public async Task ProcessAsync(ApplicationSubmittedMessage message, CancellationToken cancellationToken)
    {
        if (message.EventId == Guid.Empty)
            throw new InvalidDataException("Notification event identifier is missing.");

        await DeliverAsync(message.EventId, "Employer", message.EmployerEmail,
            $"New application for {message.JobTitle}",
            $"{message.ApplicantName} applied for {message.JobTitle} at {message.CompanyName}.",
            cancellationToken);

        await DeliverAsync(message.EventId, "Applicant", message.ApplicantEmail,
            $"Application received: {message.JobTitle}",
            $"Your application for {message.JobTitle} at {message.CompanyName} has been received.",
            cancellationToken);
    }

    private async Task DeliverAsync(Guid eventId, string kind, string recipient,
        string subject, string body, CancellationToken cancellationToken)
    {
        var record = await db.NotificationDeliveries
            .SingleOrDefaultAsync(item => item.EventId == eventId && item.RecipientKind == kind,
                cancellationToken);
        if (record?.Status == "Sent") return;

        if (record is null)
        {
            record = new NotificationDelivery
            {
                Id = Guid.NewGuid(), EventId = eventId, RecipientKind = kind,
                CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
            };
            db.NotificationDeliveries.Add(record);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(recipient))
        {
            record.Status = "Failed";
            record.LastError = "MissingRecipient";
            record.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        record.AttemptCount++;
        record.Status = "Pending";
        record.LastError = null;
        record.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            await sender.SendAsync(recipient, subject, body, cancellationToken);
            record.Status = "Sent";
            record.SentAtUtc = DateTime.UtcNow;
            record.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            record.Status = "Failed";
            record.LastError = ex.GetType().Name;
            record.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            throw;
        }
    }
}
