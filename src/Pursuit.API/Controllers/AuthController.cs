using Microsoft.AspNetCore.Mvc;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Pursuit.Application.Security;
using Microsoft.AspNetCore.Antiforgery;
using Pursuit.API.Middleware;

namespace Pursuit.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class AuthController : ControllerBase
{
    private const string AccessTokenCookieName = "pursuit_token";
    private const string RefreshTokenCookieName = "pursuit_refresh_token";
    private const string AccessTokenCookiePath = "/";
    private const string RefreshTokenCookiePath = "/api/auth/refresh";
    private const string RefreshLogoutPath = "/api/auth/refresh/logout";

    private readonly IAuthService _authService;
    private readonly IConfiguration _configuration;
    private readonly IAntiforgery _antiforgery;
    private readonly IHostEnvironment _environment;
    private readonly IAuthAttemptLimiter _attemptLimiter;

    public AuthController(
        IAuthService authService,
        IConfiguration configuration,
        IAntiforgery antiforgery,
        IHostEnvironment environment,
        IAuthAttemptLimiter attemptLimiter)
    {
        _authService = authService;
        _configuration = configuration;
        _antiforgery = antiforgery;
        _environment = environment;
        _attemptLimiter = attemptLimiter;
    }

    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        var token = _antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
        return Ok(new { token });
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register(
        [FromBody] RegisterDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _authService.RegisterAsync(dto, cancellationToken);
        SetTokenCookie(result.Token);
        SetRefreshTokenCookie(result.RefreshToken);
        return Ok(new { result.Email, result.Role });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(
        [FromBody] LoginDto dto,
        CancellationToken cancellationToken)
    {
        var source = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var decision = await _attemptLimiter.CheckLoginAsync(dto.Email, source, cancellationToken);
        if (decision == AuthAttemptDecision.Throttled)
        {
            Response.Headers.RetryAfter = "300";
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new ErrorResponse { StatusCode = 429, Message = "Too many login attempts. Try again later." });
        }
        if (decision == AuthAttemptDecision.Unavailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ErrorResponse { StatusCode = 503, Message = "Authentication temporarily unavailable." });

        AuthResponseDto result;
        try
        {
            result = await _authService.LoginAsync(dto, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            // Invalid credentials consume the reserved attempt until its window expires.
            throw;
        }
        catch
        {
            await _attemptLimiter.ReleaseSuccessfulLoginAsync(dto.Email, source, CancellationToken.None);
            throw;
        }
        if (await _attemptLimiter.ReleaseSuccessfulLoginAsync(dto.Email, source, cancellationToken)
            == AuthAttemptDecision.Unavailable)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ErrorResponse { StatusCode = 503, Message = "Authentication temporarily unavailable." });
        SetTokenCookie(result.Token);
        SetRefreshTokenCookie(result.RefreshToken);
        return Ok(new { result.Email, result.Role });
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!Request.Cookies.TryGetValue(RefreshTokenCookieName, out var refreshToken)
            || string.IsNullOrEmpty(refreshToken))
        {
            throw new UnauthorizedAccessException("Invalid refresh token.");
        }

        var result = await _authService.RefreshTokenAsync(refreshToken, cancellationToken);
        SetTokenCookie(result.Token);
        SetRefreshTokenCookie(result.RefreshToken);
        return Ok();
    }

    [HttpGet("me")]
    [Authorize]
    public IActionResult Me()
    {
        var email = User.FindFirst(ClaimTypes.Email)?.Value;
        var role = User.FindFirst(ClaimTypes.Role)?.Value;
        var tenantId = User.FindFirst("tenantId")?.Value;

        return Ok(new { email, role, tenantId });
    }

    [HttpPost("logout")]
    public IActionResult LegacyLogout()
    {
        return RedirectPreserveMethod(RefreshLogoutPath);
    }

    [HttpPost("refresh/logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (Request.Cookies.TryGetValue(RefreshTokenCookieName, out var refreshToken)
            && !string.IsNullOrEmpty(refreshToken))
        {
            await _authService.LogoutAsync(refreshToken, cancellationToken);
        }

        Response.Cookies.Delete(AccessTokenCookieName, CreateCookieOptions(AccessTokenCookiePath));
        Response.Cookies.Delete(RefreshTokenCookieName, CreateCookieOptions(RefreshTokenCookiePath));

        return Ok();
    }

    private void SetTokenCookie(string token)
    {
        var expiryMinutes = AccessTokenPolicy.ReadLifetimeMinutes(_configuration);

        Response.Cookies.Append(
            AccessTokenCookieName,
            token,
            CreateCookieOptions(AccessTokenCookiePath, DateTimeOffset.UtcNow.AddMinutes(expiryMinutes)));
    }

    private void SetRefreshTokenCookie(string refreshToken)
    {
        var expiryDays = int.Parse(_configuration["JwtSettings:RefreshTokenExpiryInDays"]!);

        Response.Cookies.Append(
            RefreshTokenCookieName,
            refreshToken,
            CreateCookieOptions(RefreshTokenCookiePath, DateTimeOffset.UtcNow.AddDays(expiryDays)));
    }

    private CookieOptions CreateCookieOptions(string path, DateTimeOffset? expires = null)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = _environment.IsProduction() || Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = path,
            Expires = expires
        };
    }
}
