using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Messages;
using Pursuit.Infrastructure.Persistence;
using Pursuit.Infrastructure.Messaging;
using Pursuit.Infrastructure.Services;
using System.Text.Json;

namespace Pursuit.IntegrationTests.Messaging;

[Collection("Integration Tests")]
public sealed class OutboxPublisherTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task BrokerFailure_LeavesEventPending_AndNewWorkerDeliversAfterRetry()
    {
        _ = factory.Server;
        var eventId = await SeedPendingAsync();
        string connectionString;
        using (var scope = factory.Services.CreateScope())
            connectionString = scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Database.GetConnectionString()!;

        var broker = new SimulatedBroker { Fail = true };
        using var services = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString))
            .AddScoped<IDbContextScope, SystemDbContextScope>()
            .AddScoped<OutboxStore>()
            .AddSingleton<IMessagePublisher>(broker)
            .BuildServiceProvider();
        var clock = new AdjustableTimeProvider(DateTimeOffset.UtcNow.AddMinutes(2));
        var firstWorker = new OutboxPublisher(services.GetRequiredService<IServiceScopeFactory>(),
            clock, NullLogger<OutboxPublisher>.Instance);
        await firstWorker.PublishPendingOnceAsync();

        using (var scope = services.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == eventId);
            row.DeliveredAtUtc.Should().BeNull();
            row.AttemptCount.Should().Be(1);
            row.LastError.Should().Be(nameof(InvalidOperationException));
            row.NextAttemptAtUtc.Should().BeAfter(clock.GetUtcNow().UtcDateTime);
        }

        broker.Fail = false;
        clock.Advance(TimeSpan.FromSeconds(3));
        var restartedWorker = new OutboxPublisher(services.GetRequiredService<IServiceScopeFactory>(),
            clock, NullLogger<OutboxPublisher>.Instance);
        await restartedWorker.PublishPendingOnceAsync();

        using var finalScope = services.CreateScope();
        var delivered = await finalScope.ServiceProvider.GetRequiredService<AppDbContext>()
            .OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == eventId);
        delivered.DeliveredAtUtc.Should().NotBeNull();
        delivered.AttemptCount.Should().Be(2);
        broker.Attempts.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Claim_IsAtomicAcrossWorkers_AndExpiredLeaseCanBeReclaimed()
    {
        _ = factory.Server;
        var eventId = await SeedPendingAsync();
        var now = DateTime.UtcNow.AddMinutes(2);

        async Task<IReadOnlyList<OutboxMessage>> Claim(string owner)
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<OutboxStore>()
                .ClaimBatchAsync(100, owner, now, CancellationToken.None);
        }

        var claims = await Task.WhenAll(Claim("worker-a"), Claim("worker-b"));
        claims.SelectMany(rows => rows).Count(row => row.Id == eventId).Should().Be(1);

        (await Claim("worker-c")).Should().NotContain(row => row.Id == eventId);

        using var lateScope = factory.Services.CreateScope();
        var store = lateScope.ServiceProvider.GetRequiredService<OutboxStore>();
        var reclaimed = await store.ClaimBatchAsync(100, "worker-c", now.AddMinutes(3), CancellationToken.None);
        reclaimed.Should().ContainSingle(row => row.Id == eventId && row.LeaseOwner == "worker-c");
        reclaimed.Single().AttemptCount.Should().Be(2);
    }

    [Fact]
    public async Task Failure_ReleasesLeaseAndSchedulesBoundedRetry()
    {
        _ = factory.Server;
        var eventId = await SeedPendingAsync();
        using var scope = factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<OutboxStore>();
        var now = DateTime.UtcNow.AddMinutes(2);
        var claimed = await store.ClaimBatchAsync(100, "worker-failure", now, CancellationToken.None);
        claimed.Should().ContainSingle(row => row.Id == eventId);

        await store.RecordFailureAsync(eventId, "worker-failure", now, "BrokerUnavailable", CancellationToken.None);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == eventId);
        row.DeliveredAtUtc.Should().BeNull();
        row.LeaseOwner.Should().BeNull();
        row.NextAttemptAtUtc.Should().BeAfter(now);
        row.NextAttemptAtUtc.Should().BeBefore(now.AddMinutes(6));
        row.LastError.Should().Be("BrokerUnavailable");
        (await store.ClaimBatchAsync(1, "too-early", now, CancellationToken.None))
            .Should().NotContain(other => other.Id == eventId);
    }

    [Fact]
    public async Task PendingEvent_IsEventuallyConfirmedAndMarkedDelivered()
    {
        _ = factory.Server;
        var eventId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.OutboxMessages.Add(new OutboxMessage
            {
                Id = eventId,
                EventType = nameof(ApplicationSubmittedMessage),
                Payload = JsonSerializer.Serialize(new ApplicationSubmittedMessage
                {
                    EventId = eventId,
                    ApplicantEmail = "applicant@example.test",
                    EmployerEmail = "employer@example.test",
                    ApplicantName = "Applicant",
                    CompanyName = "Company",
                    JobTitle = "Job"
                }),
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!timeout.IsCancellationRequested)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == eventId);
            if (row.DeliveredAtUtc is not null)
            {
                row.AttemptCount.Should().Be(1);
                row.LeaseOwner.Should().BeNull();
                return;
            }
            await Task.Delay(250, CancellationToken.None);
        }

        throw new Xunit.Sdk.XunitException("The pending event was never confirmed and marked delivered.");
    }

    private async Task<Guid> SeedPendingAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var eventId = Guid.NewGuid();
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = eventId,
            EventType = nameof(ApplicationSubmittedMessage),
            Payload = JsonSerializer.Serialize(new ApplicationSubmittedMessage { EventId = eventId }),
            CreatedAtUtc = DateTime.UtcNow,
            NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(1)
        });
        await db.SaveChangesAsync();
        return eventId;
    }

    private sealed class SimulatedBroker : IMessagePublisher
    {
        public bool Fail { get; set; }
        public int Attempts { get; private set; }

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        {
            Attempts++;
            if (Fail) throw new InvalidOperationException("Simulated broker rejection.");
            return Task.CompletedTask;
        }
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan interval) => _now = _now.Add(interval);
    }
}
