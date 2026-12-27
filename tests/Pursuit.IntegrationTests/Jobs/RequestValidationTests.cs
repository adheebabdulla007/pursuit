using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.DTOs;
using Pursuit.Domain.Enums;
using Pursuit.Infrastructure.Persistence;
using Pursuit.IntegrationTests.Infrastructure;

namespace Pursuit.IntegrationTests.Jobs;

[Collection("Integration Tests")]
public sealed class RequestValidationTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task UpdateJob_WithoutIsActive_IsRejectedAndLeavesTheJobOpen()
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        var job = await employer.PostJobAsync($"missing-flag-{Guid.NewGuid():N}");

        using var response = await employer.Client.PutAsJsonAsync($"/api/jobs/{job.Id}", new
        {
            title = "Changed", description = "A role", location = "Remote",
            salaryMin = 1_000, salaryMax = 2_000, jobType = "FullTime", version = job.Version
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("IsActive is required.");
        var stored = await employer.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{job.Id}", ApiSession.Json);
        stored!.IsActive.Should().BeTrue();
        stored.Title.Should().Be(job.Title);
    }

    [Fact]
    public async Task UpdateUserStatus_WithoutIsActive_IsRejectedAndLeavesTheAccountActive()
    {
        using var admin = await ApiSession.CreateAsync(factory, UserRole.Admin);
        using var seeker = await ApiSession.CreateAsync(factory, UserRole.JobSeeker);

        using var response = await admin.Client.PatchAsync($"/api/admin/users/{seeker.User.Id}/status",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.IgnoreQueryFilters()
            .SingleAsync(user => user.Id == seeker.User.Id)).IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData("1000", "99999999999999999999")]
    [InlineData("1000.001", "2000")]
    public async Task CreateJob_WithSalaryTheColumnCannotStore_IsRejected(string salaryMin, string salaryMax)
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        var body = $$"""
            {"title":"Role","description":"A role","location":"Remote","jobType":"FullTime",
             "salaryMin":{{salaryMin}},"salaryMax":{{salaryMax}}}
            """;

        using var response = await employer.Client.PostAsync("/api/jobs",
            new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("at most 16 whole digits");
    }
}
