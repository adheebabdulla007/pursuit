using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.DTOs;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Entities;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;

namespace Pursuit.IntegrationTests.Infrastructure;

/// <summary>A seeded account with an HTTP client signed in as that account.</summary>
internal sealed record ApiSession(HttpClient Client, User User) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<ApiSession> CreateAsync(WebApplicationFactory<Program> factory, UserRole role)
    {
        var marker = Guid.NewGuid().ToString("N");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User
        {
            Id = Guid.NewGuid(), Email = $"{role}-{marker}@test.com", PasswordHash = "x",
            FirstName = "Session", LastName = role.ToString(), Role = role
        };
        if (role == UserRole.Employer)
        {
            var tenant = new Tenant { Id = Guid.NewGuid(), Name = $"Company {marker}", Slug = marker };
            db.Tenants.Add(tenant);
            user.TenantId = tenant.Id;
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Bearer requests without cookies are exempt from the browser CSRF check.
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateToken(user));
        return new ApiSession(client, user);
    }

    public async Task<JobDto> PostJobAsync(string title, decimal salaryMin = 1_000)
    {
        using var response = await Client.PostAsJsonAsync("/api/jobs", new CreateJobDto
        {
            Title = title, Description = "A role", Location = "Remote",
            SalaryMin = salaryMin, SalaryMax = 2_000, JobType = JobType.FullTime
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JobDto>(Json))!;
    }

    public void Dispose() => Client.Dispose();
}
