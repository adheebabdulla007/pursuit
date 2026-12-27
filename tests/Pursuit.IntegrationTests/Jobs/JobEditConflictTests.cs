using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Pursuit.Application.DTOs;
using Pursuit.Domain.Enums;
using Pursuit.IntegrationTests.Infrastructure;

namespace Pursuit.IntegrationTests.Jobs;

[Collection("Integration Tests")]
public sealed class JobEditConflictTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task EditFromAStaleTab_IsRejected_AndCannotReopenAClosedJob()
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        var opened = await employer.PostJobAsync($"stale-{Guid.NewGuid():N}");

        using var close = await UpdateAsync(employer, opened, opened.Title, isActive: false);
        close.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await close.Content.ReadFromJsonAsync<JobDto>(ApiSession.Json))!;
        closed.Version.Should().NotBe(opened.Version);

        using var stale = await UpdateAsync(employer, opened, "Overwritten", isActive: true);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var stored = (await employer.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{opened.Id}", ApiSession.Json))!;
        stored.IsActive.Should().BeFalse();
        stored.Title.Should().Be(opened.Title);

        using var current = await UpdateAsync(employer, closed, "Edited", isActive: true);
        current.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SimultaneousEditsOfOneVersion_OnlyOneIsSaved()
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        var job = await employer.PostJobAsync($"race-{Guid.NewGuid():N}");

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(index => UpdateAsync(employer, job, $"Edit {index}", isActive: true)));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.Conflict).Should().Be(9);
        foreach (var response in responses) response.Dispose();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64")]
    [InlineData("AAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task EditWithoutAUsableVersion_IsRejected(string version)
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        var job = await employer.PostJobAsync($"version-{Guid.NewGuid():N}");
        job.Version = version;

        using var response = await UpdateAsync(employer, job, "Edited", isActive: true);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static Task<HttpResponseMessage> UpdateAsync(
        ApiSession employer, JobDto job, string title, bool isActive) =>
        employer.Client.PutAsJsonAsync($"/api/jobs/{job.Id}", new
        {
            title, job.Description, job.Location, job.SalaryMin, job.SalaryMax,
            jobType = job.JobType.ToString(), isActive, job.Version
        });
}
