using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Messages;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Pursuit.Infrastructure.Messaging;

public sealed class ApplicationSubmittedConsumer : BackgroundService
{
    private const string ExchangeName = "pursuit.direct";
    private const string QueueName = "application.submitted";
    private const string RoutingKey = "application.submitted";

    private readonly IRabbitMqConnectionProvider _connectionProvider;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ApplicationSubmittedConsumer> _logger;
    private IChannel? _channel;

    public ApplicationSubmittedConsumer(
        IRabbitMqConnectionProvider connectionProvider,
        IServiceScopeFactory scopeFactory,
        ILogger<ApplicationSubmittedConsumer> logger)
    {
        _connectionProvider = connectionProvider;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(2);
        const int maxDelaySeconds = 30;

        // An exception that leaves this method stops the whole host, so every setup failure is retried here.
        while (true)
        {
            try
            {
                await ConsumeUntilStoppedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ consumer setup failed, retrying in {Delay}s.", delay.TotalSeconds);
                await CloseChannelAsync(CancellationToken.None);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, maxDelaySeconds));
            }
        }
    }

    private async Task ConsumeUntilStoppedAsync(CancellationToken stoppingToken)
    {
        var connection = await _connectionProvider.GetConnectionAsync(stoppingToken);
        var channel = _channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: ExchangeName,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: QueueName,
            exchange: ExchangeName,
            routingKey: RoutingKey,
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (sender, args) =>
        {
            try
            {
                if (!ApplicationSubmittedMessageParser.TryParse(args.Body.Span, out var message))
                {
                    _logger.LogWarning("Received malformed application notification. Acknowledging to discard.");
                    await channel.BasicAckAsync(args.DeliveryTag, multiple: false);
                    return;
                }

                using var scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<ApplicationEmailDeliveryProcessor>();
                var retryDelays = new[] { 5, 10, 20, 30 };
                Exception? lastError = null;
                for (var attempt = 0; attempt <= retryDelays.Length; attempt++)
                {
                    try
                    {
                        await processor.ProcessAsync(message!, stoppingToken);
                        lastError = null;
                        break;
                    }
                    catch (EmailDeliveryException ex)
                    {
                        lastError = ex;
                        if (attempt < retryDelays.Length)
                            await Task.Delay(TimeSpan.FromSeconds(retryDelays[attempt]), stoppingToken);
                    }
                }

                if (lastError is not null)
                    _logger.LogError("Application notification exhausted SMTP retries. Error type: {ErrorType}.",
                        lastError.GetType().Name);

                await channel.BasicAckAsync(args.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Application notification infrastructure failed; re-queuing after backoff.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    await channel.BasicNackAsync(args.DeliveryTag, multiple: false, requeue: true);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Closing the channel on shutdown returns the unacknowledged delivery.
                }
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        // Once subscribed, the client library recovers dropped connections by itself.
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await CloseChannelAsync(cancellationToken);
    }

    private async Task CloseChannelAsync(CancellationToken cancellationToken)
    {
        var channel = Interlocked.Exchange(ref _channel, null);
        if (channel is null)
            return;

        try
        {
            if (channel.IsOpen)
                await channel.CloseAsync(cancellationToken: cancellationToken);

            await channel.DisposeAsync();
        }
        catch (Exception ex)
        {
            // The channel is being abandoned. The broker or client recovery may already have closed it.
            _logger.LogDebug(ex, "RabbitMQ channel was already closed.");
        }
    }
}
