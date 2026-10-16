using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Messages;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.Infrastructure.Messaging;

public sealed class OutboxPublisher(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private readonly string _leaseOwner = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    public async Task<int> PublishPendingOnceAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<OutboxStore>();
        var publisher = scope.ServiceProvider.GetRequiredService<IMessagePublisher>();
        // Claim one event at a time so a slow broker cannot expire later rows' leases.
        var rows = await store.ClaimBatchAsync(1, _leaseOwner, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

        foreach (var row in rows)
        {
            try
            {
                if (row.EventType != nameof(ApplicationSubmittedMessage))
                    throw new InvalidDataException("Unsupported outbox event type.");

                var message = JsonSerializer.Deserialize<ApplicationSubmittedMessage>(row.Payload)
                    ?? throw new JsonException("Null outbox message.");
                if (message.EventId != row.Id)
                    throw new InvalidDataException("Outbox event identifier mismatch.");

                using var publishTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                publishTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                await publisher.PublishAsync(message, publishTimeout.Token);

                if (!await store.MarkDeliveredAsync(row.Id, _leaseOwner, cancellationToken))
                    logger.LogWarning("Outbox event {EventId} was confirmed but its lease was lost.", row.Id);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Outbox publication failed for event {EventId}; retry scheduled. Error type: {ErrorType}.",
                    row.Id, ex.GetType().Name);
                await store.RecordFailureAsync(row.Id, _leaseOwner, timeProvider.GetUtcNow().UtcDateTime,
                    ex.GetType().Name, cancellationToken);
            }
        }

        return rows.Count;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var count = await PublishPendingOnceAsync(stoppingToken);
                if (count == 0)
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Outbox publisher cycle failed; retrying. Error type: {ErrorType}.",
                    ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
