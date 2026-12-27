using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Pursuit.Application.DTOs;
using Pursuit.Domain.Enums;
using Pursuit.IntegrationTests.Infrastructure;

namespace Pursuit.IntegrationTests.Jobs;

[Collection("Integration Tests")]
public sealed class DeactivatedEmployerJobsTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public async Task Deactivation_HidesJobsAndBlocksApplications_UntilReactivation()
    {
        using var employer = await ApiSession.CreateAsync(factory, UserRole.Employer);
        using var seeker = await ApiSession.CreateAsync(factory, UserRole.JobSeeker);
        using var admin = await ApiSession.CreateAsync(factory, UserRole.Admin);
        using var visitor = factory.CreateClient();
        var job = await employer.PostJobAsync($"deactivated-{Guid.NewGuid():N}");

        (await SearchCountAsync(visitor, job.Title)).Should().Be(1);
        (await SearchCountAsync(seeker.Client, job.Title)).Should().Be(1);

        await SetActiveAsync(admin, employer.User.Id, false);

        (await SearchCountAsync(visitor, job.Title)).Should().Be(0, "the cached result must be retired too");
        (await GetJobAsync(visitor, job.Id)).IsActive.Should().BeFalse();
        using (var application = await ApplyAsync(seeker, job.Id))
        {
            application.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await application.Content.ReadAsStringAsync()).Should().Contain("no longer accepting applications");
        }

        await SetActiveAsync(admin, employer.User.Id, true);

        (await SearchCountAsync(visitor, job.Title)).Should().Be(1);
        (await GetJobAsync(visitor, job.Id)).IsActive.Should().BeTrue();
    }

    private static async Task<int> SearchCountAsync(HttpClient client, string title) =>
        (await client.GetFromJsonAsync<PagedResult<JobDto>>($"/api/jobs?keyword={title}", ApiSession.Json))!.TotalCount;

    private static async Task<JobDto> GetJobAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JobDto>($"/api/jobs/{id}", ApiSession.Json))!;

    private static async Task SetActiveAsync(ApiSession admin, Guid userId, bool isActive)
    {
        using var response = await admin.Client.PatchAsJsonAsync(
            $"/api/admin/users/{userId}/status", new { isActive });
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private static async Task<HttpResponseMessage> ApplyAsync(ApiSession seeker, Guid jobId)
    {
        using var resume = new ByteArrayContent("%PDF-1.4"u8.ToArray());
        resume.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var body = new MultipartFormDataContent
        {
            { new StringContent(jobId.ToString()), "jobId" },
            { resume, "resume", "resume.pdf" }
        };
        return await seeker.Client.PostAsync("/api/applications", body);
    }
}
