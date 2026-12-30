using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using Pursuit.Application.Interfaces;

namespace Pursuit.Infrastructure.Identity;

/// <summary>
/// PBKDF2-HMAC-SHA256. Hashes are stored as "v2.{iterations}.{base64(salt + key)}".
/// Values without that prefix are from the first format, which always used 100,000 iterations.
/// </summary>
public sealed class PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 600_000;
    private const int LegacyIterations = 100_000;
    private const string VersionPrefix = "v2.";
    private const KeyDerivationPrf Algorithm = KeyDerivationPrf.HMACSHA256;

    public string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] combined = [.. salt, .. Derive(password, salt, Iterations)];

        return $"{VersionPrefix}{Iterations}.{Convert.ToBase64String(combined)}";
    }

    public bool Verify(string password, string? hash)
    {
        if (hash is null || !TryParse(hash, out var iterations, out var combined))
        {
            _ = Derive(password, new byte[SaltSize], Iterations);
            return false;
        }

        byte[] actualHash = Derive(password, combined[..SaltSize], iterations);
        return CryptographicOperations.FixedTimeEquals(actualHash, combined.AsSpan(SaltSize));
    }

    public bool NeedsRehash(string hash) =>
        TryParse(hash, out var iterations, out _) && iterations < Iterations;

    private static bool TryParse(string hash, out int iterations, out byte[] combined)
    {
        iterations = LegacyIterations;
        combined = new byte[SaltSize + HashSize];
        var encoded = hash;

        if (hash.StartsWith(VersionPrefix, StringComparison.Ordinal))
        {
            var parts = hash.Split('.');
            if (parts.Length != 3
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
                || iterations < 1)
                return false;
            encoded = parts[2];
        }

        return Convert.TryFromBase64String(encoded, combined, out var written) && written == combined.Length;
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        KeyDerivation.Pbkdf2(password, salt, Algorithm, iterations, HashSize);
}
