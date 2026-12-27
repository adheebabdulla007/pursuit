using System.Text.Json;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Interfaces;
using StackExchange.Redis;

namespace Pursuit.Infrastructure.Caching;

public sealed class RedisCacheService : ICacheService
{
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly ILogger<RedisCacheService> _logger;

    public RedisCacheService(IConnectionMultiplexer connectionMultiplexer, ILogger<RedisCacheService> logger)
    {
        _connectionMultiplexer = connectionMultiplexer;
        _logger = logger;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        if (!_connectionMultiplexer.IsConnected)
            return default;

        try
        {
            var db = _connectionMultiplexer.GetDatabase();
            var value = await db.StringGetAsync(key);

            if (value.IsNullOrEmpty)
                return default;

            return JsonSerializer.Deserialize<T>(value.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis GET failed for key {Key}. Treating as cache miss.", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        if (!_connectionMultiplexer.IsConnected)
            return;

        try
        {
            var db = _connectionMultiplexer.GetDatabase();
            var serialized = JsonSerializer.Serialize(value);
            await db.StringSetAsync(key, serialized, ttl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis SET failed for key {Key}. Cache not populated.", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        if (!_connectionMultiplexer.IsConnected)
            return;

        try
        {
            var db = _connectionMultiplexer.GetDatabase();
            await db.KeyDeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis DELETE failed for key {Key}.", key);
        }
    }

    public async Task<string?> GetVersionAsync(string key, CancellationToken cancellationToken = default)
    {
        if (!_connectionMultiplexer.IsConnected)
            return null;

        try
        {
            var value = await _connectionMultiplexer.GetDatabase().StringGetAsync(key);
            return value.IsNullOrEmpty ? "initial" : value.ToString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis version GET failed for key {Key}. Bypassing the cache.", key);
            return null;
        }
    }

    public async Task RenewVersionAsync(string key, CancellationToken cancellationToken = default)
    {
        if (!_connectionMultiplexer.IsConnected)
            return;

        try
        {
            await _connectionMultiplexer.GetDatabase().StringSetAsync(key, Guid.NewGuid().ToString("N"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis version SET failed for key {Key}.", key);
        }
    }
}
