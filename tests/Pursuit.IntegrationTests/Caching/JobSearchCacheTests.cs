using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Application.Common;
using Pursuit.Application.Interfaces;
using Pursuit.Domain.Enums;

namespace Pursuit.IntegrationTests.Caching;

[Collection("Integration Tests")]
public sealed class JobSearchCacheTests(CustomWebApplicationFactory factory)
{
    [Fact]
    public void Key_KeepsDifferentFiltersApart()
    {
        var first = JobSearchCache.BuildKey("v", "a:b", "c", null, 1, 10);
        var second = JobSearchCache.BuildKey("v", "a", "b:c", null, 1, 10);

        first.Should().NotBe(second);
    }

    [Fact]
    public void Key_TreatsMissingAndBlankTextAsTheSameFilter()
    {
        JobSearchCache.BuildKey("v", null, " ", JobType.Remote, 1, 10)
            .Should().Be(JobSearchCache.BuildKey("v", "", null, JobType.Remote, 1, 10));
    }

    [Fact]
    public async Task ResultReadBeforeAWrite_IsNotServedAfterTheWrite()
    {
        var cache = factory.Services.GetRequiredService<ICacheService>();
        var versionBeforeWrite = await cache.GetVersionAsync(JobSearchCache.VersionKey);
        versionBeforeWrite.Should().NotBeNull();

        await cache.RenewVersionAsync(JobSearchCache.VersionKey);

        (await cache.GetVersionAsync(JobSearchCache.VersionKey)).Should().NotBe(versionBeforeWrite);
    }

    [Theory]
    [InlineData("keyword")]
    [InlineData("location")]
    public async Task Search_RejectsOversizedText(string parameter)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/jobs?{parameter}={new string('x', 201)}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()
            .Should().Be("Search text must be 200 characters or less.");
    }
}
