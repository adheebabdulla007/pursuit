using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Pursuit.API.Controllers;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;

namespace Pursuit.IntegrationTests.Auth;

public sealed class AuthCookieSecurityTests
{
    [Theory]
    [InlineData("Production", "http", true)]
    [InlineData("Development", "http", false)]
    [InlineData("Development", "https", true)]
    public async Task LoginCookies_UseSecureFlagForProductionOrHttps(
        string environmentName, string requestScheme, bool expectedSecure)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["JwtSettings:ExpiryInMinutes"] = "15",
                ["JwtSettings:RefreshTokenExpiryInDays"] = "7"
            }).Build();
        var http = new DefaultHttpContext();
        http.Request.Scheme = requestScheme;
        var controller = new AuthController(new FakeAuthService(), configuration, null!,
            new TestEnvironment(environmentName), new AllowAuthAttemptLimiter())
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };

        await controller.Login(new LoginDto { Email = "person@example.com", Password = "test-only" }, default);

        var cookies = http.Response.Headers.SetCookie.ToArray();
        Assert.Equal(2, cookies.Length);
        Assert.All(cookies, cookie => Assert.Equal(expectedSecure, cookie!.Contains("; secure", StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class FakeAuthService : IAuthService
    {
        public Task<AuthResponseDto> LoginAsync(LoginDto dto, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuthResponseDto
            {
                Token = "test-access-token",
                RefreshToken = "test-refresh-token",
                Email = dto.Email,
                Role = "JobSeeker"
            });

        public Task<AuthResponseDto> RegisterAsync(RegisterDto dto, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AuthResponseDto> RefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class AllowAuthAttemptLimiter : IAuthAttemptLimiter
    {
        public Task<AuthAttemptDecision> CheckLoginAsync(string email, string source,
            CancellationToken cancellationToken) => Task.FromResult(AuthAttemptDecision.Allowed);
        public Task<AuthAttemptDecision> ReleaseSuccessfulLoginAsync(string email, string source,
            CancellationToken cancellationToken) => Task.FromResult(AuthAttemptDecision.Allowed);
    }

    private sealed class TestEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Pursuit";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
