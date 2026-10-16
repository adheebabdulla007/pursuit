using System.Data;
using Microsoft.EntityFrameworkCore;

namespace Pursuit.Infrastructure.Persistence;

public sealed class OutboxStore(AppDbContext db)
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimBatchAsync(
        int batchSize, string leaseOwner, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (batchSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (string.IsNullOrWhiteSpace(leaseOwner) || leaseOwner.Length > 100)
            throw new ArgumentException("A bounded lease owner is required.", nameof(leaseOwner));

        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE TOP (@BatchSize) dbo.OutboxMessages WITH (ROWLOCK, UPDLOCK)
                SET LeaseOwner = @LeaseOwner,
                    LeaseExpiresAtUtc = @LeaseExpiresAtUtc,
                    AttemptCount = AttemptCount + 1
                OUTPUT inserted.Id, inserted.EventType, inserted.Payload, inserted.CreatedAtUtc,
                       inserted.NextAttemptAtUtc, inserted.AttemptCount, inserted.LeaseOwner,
                       inserted.LeaseExpiresAtUtc, inserted.DeliveredAtUtc, inserted.LastError
                WHERE DeliveredAtUtc IS NULL
                  AND NextAttemptAtUtc <= @UtcNow
                  AND (LeaseExpiresAtUtc IS NULL OR LeaseExpiresAtUtc <= @UtcNow)
                """;
            AddParameter(command, "@BatchSize", batchSize);
            AddParameter(command, "@LeaseOwner", leaseOwner);
            AddParameter(command, "@LeaseExpiresAtUtc", utcNow.Add(LeaseDuration));
            AddParameter(command, "@UtcNow", utcNow);

            var rows = new List<OutboxMessage>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new OutboxMessage
                {
                    Id = reader.GetGuid(0),
                    EventType = reader.GetString(1),
                    Payload = reader.GetString(2),
                    CreatedAtUtc = reader.GetDateTime(3),
                    NextAttemptAtUtc = reader.GetDateTime(4),
                    AttemptCount = reader.GetInt32(5),
                    LeaseOwner = reader.IsDBNull(6) ? null : reader.GetString(6),
                    LeaseExpiresAtUtc = reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                    DeliveredAtUtc = reader.IsDBNull(8) ? null : reader.GetDateTime(8),
                    LastError = reader.IsDBNull(9) ? null : reader.GetString(9)
                });
            }
            return rows;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public async Task<bool> MarkDeliveredAsync(
        Guid eventId, string leaseOwner, CancellationToken cancellationToken)
    {
        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.OutboxMessages
            SET DeliveredAtUtc = SYSUTCDATETIME(), LeaseOwner = NULL,
                LeaseExpiresAtUtc = NULL, LastError = NULL
            WHERE Id = {eventId} AND LeaseOwner = {leaseOwner} AND DeliveredAtUtc IS NULL
            """, cancellationToken);
        return updated == 1;
    }

    public async Task<bool> RecordFailureAsync(
        Guid eventId, string leaseOwner, DateTime utcNow,
        string errorClassification, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(errorClassification) || errorClassification.Length > 100)
            throw new ArgumentException("A bounded error classification is required.", nameof(errorClassification));

        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.OutboxMessages
            SET LeaseOwner = NULL, LeaseExpiresAtUtc = NULL,
                LastError = {errorClassification},
                NextAttemptAtUtc = DATEADD(SECOND,
                    CASE WHEN AttemptCount >= 8 THEN 300
                         ELSE CAST(POWER(CAST(2 AS bigint), AttemptCount) AS int) END,
                    {utcNow})
            WHERE Id = {eventId} AND LeaseOwner = {leaseOwner} AND DeliveredAtUtc IS NULL
            """, cancellationToken);
        return updated == 1;
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
