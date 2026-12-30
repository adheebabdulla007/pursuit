using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Interfaces;
using StackExchange.Redis;

namespace Pursuit.Infrastructure.Caching;

public sealed class RedisAuthAttemptLimiter : IAuthAttemptLimiter
{
    private const int WindowSeconds = 300;
    // Keyed by account and source together, so guessing from one place cannot lock the owner out elsewhere.
    private const int AccountSourceLimit = 10;

    // Bounds guessing against one account that is spread over many sources.
    private const int AccountLimit = 100;
    private const int SourceLimit = 200;
    private const string IncrementWithExpiry = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
        return count
        """;
    private const string ReserveAccount = """
        for index = 1, 2 do
            if tonumber(redis.call('GET', KEYS[index]) or '0') >= tonumber(ARGV[index]) then return 0 end
        end
        for index = 1, 2 do
            if redis.call('INCR', KEYS[index]) == 1 then redis.call('EXPIRE', KEYS[index], ARGV[3]) end
        end
        return 1
        """;

    private const string ReleaseReservations = """
        for index = 1, #KEYS do
            local count = tonumber(redis.call('GET', KEYS[index]) or '0')
            if count <= 1 then redis.call('DEL', KEYS[index])
            else redis.call('DECR', KEYS[index]) end
        end
        return 1
        """;

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisAuthAttemptLimiter> _logger;

    public RedisAuthAttemptLimiter(
        IConnectionMultiplexer redis,
        ILogger<RedisAuthAttemptLimiter> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<AuthAttemptDecision> CheckLoginAsync(
        string email, string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var database = _redis.GetDatabase();
            var sourceCount = await IncrementAsync(database,
                SourceKey(source));
            if (sourceCount > SourceLimit)
                return AuthAttemptDecision.Throttled;

            var reserved = await database.ScriptEvaluateAsync(ReserveAccount,
                [AccountSourceKey(email, source), AccountKey(email)],
                [AccountSourceLimit, AccountLimit, WindowSeconds]);
            return (long)reserved == 1 ? AuthAttemptDecision.Allowed : AuthAttemptDecision.Throttled;
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            _logger.LogWarning(exception, "Authentication rate-limit store is unavailable.");
            return AuthAttemptDecision.Unavailable;
        }
    }

    public async Task<AuthAttemptDecision> ReleaseSuccessfulLoginAsync(
        string email, string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _redis.GetDatabase().ScriptEvaluateAsync(ReleaseReservations,
                [AccountSourceKey(email, source), AccountKey(email), SourceKey(source)]);
            return AuthAttemptDecision.Allowed;
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            _logger.LogWarning(exception, "Authentication rate-limit store is unavailable.");
            return AuthAttemptDecision.Unavailable;
        }
    }

    private static string AccountKey(string email) =>
        $"pursuit:auth:login:account:{Hash(email.Trim().ToUpperInvariant())}";

    private static string AccountSourceKey(string email, string source) =>
        $"pursuit:auth:login:account-source:{Hash($"{email.Trim().ToUpperInvariant()}\n{source}")}";

    private static string SourceKey(string source) =>
        $"pursuit:auth:login:source:{Hash(source)}";

    private static async Task<long> IncrementAsync(IDatabase database, string key)
    {
        var result = await database.ScriptEvaluateAsync(IncrementWithExpiry,
            [key], [WindowSeconds]);
        return (long)result;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
