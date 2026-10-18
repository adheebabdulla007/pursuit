using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Pursuit.Application.Interfaces;
using StackExchange.Redis;

namespace Pursuit.Infrastructure.Caching;

public sealed class RedisAuthAttemptLimiter : IAuthAttemptLimiter
{
    private const int WindowSeconds = 300;
    private const int AccountLimit = 10;
    private const int SourceLimit = 200;
    private const string IncrementWithExpiry = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[1]) end
        return count
        """;
    private const string ReserveAccount = """
        local count = tonumber(redis.call('GET', KEYS[1]) or '0')
        if count >= tonumber(ARGV[1]) then return 0 end
        count = redis.call('INCR', KEYS[1])
        if count == 1 then redis.call('EXPIRE', KEYS[1], ARGV[2]) end
        return 1
        """;
    private const string ReleaseReservations = """
        for index = 1, 2 do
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
                [AccountKey(email)], [AccountLimit, WindowSeconds]);
            return (long)reserved == 1 ? AuthAttemptDecision.Allowed : AuthAttemptDecision.Throttled;
        }
        catch (RedisException exception)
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
                [AccountKey(email), SourceKey(source)]);
            return AuthAttemptDecision.Allowed;
        }
        catch (RedisException exception)
        {
            _logger.LogWarning(exception, "Authentication rate-limit store is unavailable.");
            return AuthAttemptDecision.Unavailable;
        }
    }

    private static string AccountKey(string email) =>
        $"pursuit:auth:login:account:{Hash(email.Trim().ToUpperInvariant())}";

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
