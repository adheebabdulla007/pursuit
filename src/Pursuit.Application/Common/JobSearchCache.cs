using Pursuit.Domain.Enums;

namespace Pursuit.Application.Common;

/// <summary>
/// Search results are cached under a version. Any change to what the public can see renews the version,
/// so a search that read the database before the change can only store its result under the retired version.
/// </summary>
public static class JobSearchCache
{
    public const string VersionKey = "pursuit:jobs:search-version";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public static string BuildKey(
        string version,
        string? title,
        string? location,
        JobType? jobType,
        int page,
        int pageSize)
    {
        // Escaping removes the separator from user text, so different filters cannot share a key.
        return $"pursuit:jobs:search:{version}:{Escape(title)}:{Escape(location)}:{jobType}:{page}:{pageSize}";
    }

    private static string Escape(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : Uri.EscapeDataString(value);
}
