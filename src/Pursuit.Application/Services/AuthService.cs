using Microsoft.Extensions.Configuration;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Application.Security;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Domain.Exceptions;

namespace Pursuit.Application.Services;

public sealed class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly int _refreshTokenExpiryInDays;

    public AuthService(
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        IConfiguration configuration)
    {
        _userRepository = userRepository;
        _tenantRepository = tenantRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _refreshTokenExpiryInDays = int.Parse(
            configuration["JwtSettings:RefreshTokenExpiryInDays"]
            ?? throw new InvalidOperationException("JwtSettings:RefreshTokenExpiryInDays is not configured."));
    }

    public async Task<AuthResponseDto> RegisterAsync(RegisterDto dto, CancellationToken cancellationToken = default)
    {
        if (!RegistrationRolePolicy.TryParse(dto.Role, out var role))
            throw new InvalidRequestException("Invalid role. Valid values are Employer, JobSeeker.");

        if (await _userRepository.ExistsByEmailAsync(dto.Email, cancellationToken))
            throw new BusinessRuleException($"An account with email {dto.Email} already exists.");

        Tenant? tenant = null;

        if (role == UserRole.Employer)
        {
            if (string.IsNullOrWhiteSpace(dto.TenantName))
                throw new InvalidRequestException("Company name is required for employer registration.");

            var slug = GenerateSlug(dto.TenantName);

            if (await _tenantRepository.ExistsBySlugAsync(slug, cancellationToken))
                throw new BusinessRuleException($"A company with the name '{dto.TenantName}' already exists.");

            tenant = new Tenant
            {
                Id = Guid.NewGuid(),
                Name = dto.TenantName,
                Slug = slug,
                IsActive = true
            };
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            Email = dto.Email,
            PasswordHash = _passwordHasher.Hash(dto.Password),
            Role = role,
            TenantId = tenant?.Id
        };

        await _userRepository.AddAccountAsync(user, tenant, cancellationToken);

        return await IssueSessionAsync(user.Id, user.PasswordHash, cancellationToken);
    }

    public async Task<AuthResponseDto> LoginAsync(LoginDto dto, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(dto.Email, cancellationToken);

        if (!_passwordHasher.Verify(dto.Password, user?.PasswordHash) || user is null)
            throw new UnauthorizedAccessException("Invalid email or password.");

        // Only a successful login has the plain password needed to strengthen an older hash.
        var upgradedHash = _passwordHasher.NeedsRehash(user.PasswordHash)
            ? _passwordHasher.Hash(dto.Password)
            : null;

        return await IssueSessionAsync(user.Id, user.PasswordHash, cancellationToken, upgradedHash);
    }

    private Task<AuthResponseDto> IssueSessionAsync(Guid userId, string verifiedPasswordHash,
        CancellationToken cancellationToken, string? upgradedHash = null)
    {
        return _refreshTokenRepository.ExecuteWithUserLockAsync(userId, async () =>
        {
            var user = await _userRepository.GetByIdIgnoringFiltersAsync(userId, cancellationToken)
                ?? throw new UnauthorizedAccessException("Invalid email or password.");
            if (user.PasswordHash != verifiedPasswordHash)
                throw new UnauthorizedAccessException("Invalid email or password.");
            await EnsureAccountAllowedAsync(user, cancellationToken);
            if (upgradedHash is not null)
            {
                user.PasswordHash = upgradedHash;
                await _userRepository.UpdateAsync(user, cancellationToken);
            }

            return new AuthResponseDto
            {
                Token = _tokenService.GenerateToken(user),
                RefreshToken = await GenerateAndStoreRefreshTokenAsync(user.Id, cancellationToken),
                Email = user.Email,
                Role = user.Role.ToString()
            };
        }, cancellationToken);
    }

    private async Task EnsureAccountAllowedAsync(User user, CancellationToken cancellationToken)
    {
        if (!user.IsActive)
            throw new UnauthorizedAccessException("This account has been deactivated.");
        if (!await _userRepository.IsAuthenticationAllowedAsync(user.Id, user.SecurityVersion,
            user.Role, user.TenantId, cancellationToken))
            throw new UnauthorizedAccessException("This account is unavailable.");
    }

    public async Task<AuthResponseDto> RefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var tokenHash = _tokenService.HashToken(refreshToken);

        var response = await _refreshTokenRepository.ExecuteWithTokenLockAsync(
            tokenHash, () => RotateRefreshTokenAsync(tokenHash, cancellationToken), cancellationToken);
        // Replay revocation must commit before returning an authentication failure.
        return response ?? throw new UnauthorizedAccessException("Invalid refresh token.");
    }

    private async Task<AuthResponseDto?> RotateRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken)
    {
        var existingToken = await _refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken)
            ?? throw new UnauthorizedAccessException("Invalid refresh token.");

        if (existingToken.IsRevoked)
        {
            // Reuse of an already-rotated-away token — treat as a theft signal,
            // revoke every refresh token for this user, not just this one.
            await _refreshTokenRepository.RevokeAllForUserAsync(existingToken.UserId, cancellationToken);
            return null;
        }

        if (existingToken.ExpiresAt <= DateTime.UtcNow)
            throw new UnauthorizedAccessException("Invalid refresh token.");

        await EnsureAccountAllowedAsync(existingToken.User, cancellationToken);

        var newRawRefreshToken = _tokenService.GenerateRefreshToken();
        var newRefreshTokenEntity = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = existingToken.UserId,
            TokenHash = _tokenService.HashToken(newRawRefreshToken),
            ExpiresAt = DateTime.UtcNow.AddDays(_refreshTokenExpiryInDays),
            IsRevoked = false
        };

        await _refreshTokenRepository.AddAsync(newRefreshTokenEntity, cancellationToken);

        existingToken.IsRevoked = true;
        existingToken.ReplacedByTokenId = newRefreshTokenEntity.Id;
        await _refreshTokenRepository.UpdateAsync(existingToken, cancellationToken);

        var newAccessToken = _tokenService.GenerateToken(existingToken.User);

        return new AuthResponseDto
        {
            Token = newAccessToken,
            RefreshToken = newRawRefreshToken,
            Email = existingToken.User.Email,
            Role = existingToken.User.Role.ToString()
        };
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var tokenHash = _tokenService.HashToken(refreshToken);
        await _refreshTokenRepository.ExecuteWithTokenLockAsync(tokenHash, async () =>
        {
            var existingToken = await _refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken);

            if (existingToken is null)
                return false;

            await _refreshTokenRepository.RevokeTokenChainAsync(
                existingToken.UserId, existingToken.Id, cancellationToken);
            return true;
        }, cancellationToken);
    }

    private async Task<string> GenerateAndStoreRefreshTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rawToken = _tokenService.GenerateRefreshToken();

        var refreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = _tokenService.HashToken(rawToken),
            ExpiresAt = DateTime.UtcNow.AddDays(_refreshTokenExpiryInDays),
            IsRevoked = false
        };

        await _refreshTokenRepository.AddAsync(refreshToken, cancellationToken);

        return rawToken;
    }

    private static string GenerateSlug(string name)
    {
        return name.Trim().ToLowerInvariant()
            .Replace(" ", "-")
            .Replace("'", string.Empty)
            .Replace(".", string.Empty)
            .Replace(",", string.Empty);
    }
}
