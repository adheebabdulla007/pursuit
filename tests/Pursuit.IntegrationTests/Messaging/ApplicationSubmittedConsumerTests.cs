using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pursuit.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace Pursuit.IntegrationTests.Messaging;

[Collection("Integration Tests")]
public sealed class ApplicationSubmittedConsumerTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task BrokerDroppingDuringSetup_IsRetriedInsteadOfStoppingTheHost()
    {
        var connections = factory.Services.GetRequiredService<IConnectionFactory>();
        await using var dropped = await connections.CreateConnectionAsync();
        await dropped.CloseAsync();
        await using var healthy = await connections.CreateConnectionAsync();
        var provider = new SequenceConnectionProvider(dropped, healthy);
        using var consumer = new ApplicationSubmittedConsumer(
            provider,
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ApplicationSubmittedConsumer>.Instance);

        await consumer.StartAsync(CancellationToken.None);
        try
        {
            (await WaitForConsumerAsync(healthy)).Should().BeTrue();
            provider.Calls.Should().Be(2);
            consumer.ExecuteTask!.IsCompleted.Should().BeFalse();
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }

        consumer.ExecuteTask!.IsFaulted.Should().BeFalse();
    }

    private static async Task<bool> WaitForConsumerAsync(IConnection connection)
    {
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync("application.submitted", durable: true, exclusive: false, autoDelete: false);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if ((await channel.QueueDeclarePassiveAsync("application.submitted")).ConsumerCount > 0)
                return true;
            await Task.Delay(100);
        }
        return false;
    }

    private sealed class SequenceConnectionProvider(params IConnection[] connections) : IRabbitMqConnectionProvider
    {
        public int Calls { get; private set; }

        public Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(connections[Math.Min(Calls++, connections.Length - 1)]);
    }
}
