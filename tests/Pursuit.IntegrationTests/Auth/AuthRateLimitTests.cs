using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Pursuit.IntegrationTests.Auth;

[Collection("Integration Tests")]
public sealed class AuthRateLimitTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task Login_StopsRepeatedPasswordGuessesAcrossRequests()
    {
        using var client = factory.CreateClient();
        var email = $"throttle-{Guid.NewGuid()}@example.com";
        using (var register = await PostWithCsrfAsync(client, "/api/auth/register", new RegisterDto
        {
            FirstName = "Rate", LastName = "Limit", Email = email,
            Password = "ValidPassword123!", Role = "JobSeeker"
        }))
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var response = await PostWithCsrfAsync(client, "/api/auth/login", new LoginDto
            {
                Email = email,
                Password = "WrongPassword123!"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var limited = await PostWithCsrfAsync(client, "/api/auth/login", new LoginDto
        {
            Email = email,
            Password = "WrongPassword123!"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter is not null);
    }

    [Fact]
    public async Task Login_DoesNotLockAccountAfterSuccessfulLogins()
    {
        using var client = factory.CreateClient();
        var email = $"successful-{Guid.NewGuid()}@example.com";
        using (var register = await PostWithCsrfAsync(client, "/api/auth/register", new RegisterDto
        {
            FirstName = "Valid", LastName = "User", Email = email,
            Password = "ValidPassword123!", Role = "JobSeeker"
        }))
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        for (var attempt = 0; attempt < 12; attempt++)
        {
            using var response = await PostWithCsrfAsync(client, "/api/auth/login", new LoginDto
            {
                Email = email, Password = "ValidPassword123!"
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Login_ParallelGuessesCannotExceedAccountBudget()
    {
        using var client = factory.CreateClient();
        var email = $"parallel-{Guid.NewGuid()}@example.com";
        using (var register = await PostWithCsrfAsync(client, "/api/auth/register", new RegisterDto
        {
            FirstName = "Parallel", LastName = "Limit", Email = email,
            Password = "ValidPassword123!", Role = "JobSeeker"
        }))
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        var requests = Enumerable.Range(0, 20).Select(_ => PostWithCsrfAsync(client,
            "/api/auth/login", new LoginDto { Email = email, Password = "WrongPassword123!" }));
        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized));
            Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task SuccessfulLogins_DoNotConsumeSharedSourceBudget()
    {
        _ = factory.Server;
        var limiter = factory.Services.GetRequiredService<IAuthAttemptLimiter>();
        var email = $"source-{Guid.NewGuid()}@example.com";
        var source = $"shared-proxy-{Guid.NewGuid()}";
        for (var attempt = 0; attempt < 205; attempt++)
        {
            Assert.Equal(AuthAttemptDecision.Allowed,
                await limiter.CheckLoginAsync(email, source, CancellationToken.None));
            Assert.Equal(AuthAttemptDecision.Allowed,
                await limiter.ReleaseSuccessfulLoginAsync(email, source, CancellationToken.None));
        }
    }

    [Fact]
    public async Task FailedGuessesFromOneSource_DoNotLockTheOwnerOutElsewhere()
    {
        _ = factory.Server;
        var limiter = factory.Services.GetRequiredService<IAuthAttemptLimiter>();
        var email = $"victim-{Guid.NewGuid()}@example.com";
        for (var attempt = 0; attempt < 10; attempt++)
            Assert.Equal(AuthAttemptDecision.Allowed,
                await limiter.CheckLoginAsync(email, $"attacker-{email}", CancellationToken.None));

        Assert.Equal(AuthAttemptDecision.Throttled,
            await limiter.CheckLoginAsync(email, $"attacker-{email}", CancellationToken.None));
        Assert.Equal(AuthAttemptDecision.Allowed,
            await limiter.CheckLoginAsync(email, $"owner-{email}", CancellationToken.None));
    }

    [Fact]
    public async Task GuessesSpreadOverManySources_AreStillBoundedPerAccount()
    {
        _ = factory.Server;
        var limiter = factory.Services.GetRequiredService<IAuthAttemptLimiter>();
        var email = $"distributed-{Guid.NewGuid()}@example.com";
        for (var attempt = 0; attempt < 100; attempt++)
            Assert.Equal(AuthAttemptDecision.Allowed,
                await limiter.CheckLoginAsync(email, $"{email}-{attempt}", CancellationToken.None));

        Assert.Equal(AuthAttemptDecision.Throttled,
            await limiter.CheckLoginAsync(email, $"{email}-last", CancellationToken.None));
    }

    private static async Task<HttpResponseMessage> PostWithCsrfAsync<T>(HttpClient client, string path, T body)
    {
        using var bootstrap = await client.GetAsync("/api/auth/csrf");
        bootstrap.EnsureSuccessStatusCode();
        var token = (await bootstrap.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }
}
