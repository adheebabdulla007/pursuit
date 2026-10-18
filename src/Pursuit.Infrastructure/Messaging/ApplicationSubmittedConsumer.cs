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
        var connection = await ConnectWithRetryAsync(stoppingToken);
        _channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await _channel.ExchangeDeclareAsync(
            exchange: ExchangeName,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await _channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await _channel.QueueBindAsync(
            queue: QueueName,
            exchange: ExchangeName,
            routingKey: RoutingKey,
            cancellationToken: stoppingToken);

        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);

        consumer.ReceivedAsync += async (sender, args) =>
        {
            try
            {
                if (!ApplicationSubmittedMessageParser.TryParse(args.Body.Span, out var message))
                {
                    _logger.LogWarning("Received malformed application notification. Acknowledging to discard.");
                    await _channel.BasicAckAsync(args.DeliveryTag, multiple: false);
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

                await _channel.BasicAckAsync(args.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Application notification infrastructure failed; re-queuing after backoff.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    await _channel.BasicNackAsync(args.DeliveryTag, multiple: false, requeue: true);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Closing the channel on shutdown returns the unacknowledged delivery.
                }
            }
        };

        await _channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // stoppingToken cancelled — application is shutting down, exit cleanly
        }
    }

    private async Task<IConnection> ConnectWithRetryAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(2);
        const int maxDelaySeconds = 30;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                return await _connectionProvider.GetConnectionAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ connection failed, retrying in {Delay}s.", delay.TotalSeconds);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, maxDelaySeconds));
            }
        }

        throw new OperationCanceledException(stoppingToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        var channel = Interlocked.Exchange(ref _channel, null);
        if (channel is null)
            return;

        try
        {
            if (channel.IsOpen)
                await channel.CloseAsync(cancellationToken: cancellationToken);

            await channel.DisposeAsync();
        }
        catch (ObjectDisposedException)
        {
            // RabbitMQ recovery can dispose the channel while the host is stopping.
        }
    }
}
