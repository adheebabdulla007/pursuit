using System.Web;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Pursuit.Infrastructure.Storage;

namespace Pursuit.IntegrationTests.Applications;

public sealed class ResumeDownloadUrlTests
{
    private const string InternalUrl = "http://azurite:10000/devstoreaccount1/resumes/0f8fad5b.docx";

    [Theory]
    [InlineData(null, "http://azurite:10000")]
    [InlineData("http://localhost:10000", "http://localhost:10000")]
    [InlineData("https://files.example.com", "https://files.example.com")]
    public async Task DownloadUrl_UsesTheAddressTheBrowserCanReach(string? publicEndpoint, string expectedOrigin)
    {
        var url = new Uri(await Storage(publicEndpoint).GetDownloadUrlAsync(InternalUrl, TimeSpan.FromMinutes(15)));

        url.GetLeftPart(UriPartial.Authority).Should().Be(expectedOrigin);
        url.AbsolutePath.Should().Be("/devstoreaccount1/resumes/0f8fad5b.docx");
        var query = HttpUtility.ParseQueryString(url.Query);
        query["sig"].Should().NotBeNullOrEmpty();
        query["sp"].Should().Be("r");
        query["rscd"].Should().Be("attachment; filename=\"resume.docx\"");
    }

    private static AzureBlobStorageService Storage(string? publicEndpoint) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureBlobSettings:ConnectionString"] = "UseDevelopmentStorage=true;DevelopmentStorageProxyUri=http://azurite",
            ["AzureBlobSettings:ContainerName"] = "resumes",
            ["AzureBlobSettings:PublicEndpoint"] = publicEndpoint
        }).Build(),
        NullLogger<AzureBlobStorageService>.Instance);
}
