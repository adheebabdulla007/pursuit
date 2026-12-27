namespace Pursuit.Application.Interfaces;

public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default);

    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default);

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Returns the current version stored at the key, or null when the cache is unavailable.</summary>
    Task<string?> GetVersionAsync(string key, CancellationToken cancellationToken = default);

    Task RenewVersionAsync(string key, CancellationToken cancellationToken = default);
}