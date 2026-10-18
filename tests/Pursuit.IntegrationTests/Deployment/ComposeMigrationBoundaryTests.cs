using System.Diagnostics;
using System.Text.Json;

namespace Pursuit.IntegrationTests.Deployment;

public sealed class ComposeMigrationBoundaryTests
{
    [Theory]
    [InlineData("docker-compose.yml", "migrate", "sqlserver", "PursuitDb")]
    [InlineData("docker-compose.e2e.yml", "migrate-e2e", "sqlserver-e2e", "PursuitDb")]
    public async Task ResolvedComposeConfig_DefinesOneShotMigrationService(
        string composeFile,
        string migrationService,
        string sqlService,
        string databaseName)
    {
        using var config = await ResolveComposeConfigAsync(composeFile);
        var services = config.RootElement.GetProperty("services");
        var migration = services.GetProperty(migrationService);

        Assert.Contains("/app/migrations/efbundle", migration.GetProperty("entrypoint").GetRawText());
        Assert.Equal(
            "service_healthy",
            migration.GetProperty("depends_on").GetProperty(sqlService).GetProperty("condition").GetString());
        Assert.False(migration.TryGetProperty("ports", out _));
        var environment = migration.GetProperty("environment").GetRawText();
        Assert.Contains("ConnectionStrings__DefaultConnection", environment);
        Assert.Contains($"Database={databaseName}", environment);
    }

    [Fact]
    public async Task ResolvedLocalComposeConfig_BlocksApiUntilMigrationSucceeds()
    {
        using var config = await ResolveComposeConfigAsync("docker-compose.yml");
        var api = config.RootElement.GetProperty("services").GetProperty("api");

        Assert.Equal(
            "service_completed_successfully",
            api.GetProperty("depends_on").GetProperty("migrate").GetProperty("condition").GetString());
    }

    [Fact]
    public async Task LocalCompose_DisablesSmtpWithoutEmbeddingCredentials()
    {
        using var config = await ResolveComposeConfigAsync("docker-compose.yml");
        var environment = config.RootElement.GetProperty("services").GetProperty("api")
            .GetProperty("environment");

        Assert.Equal("false", environment.GetProperty("SmtpSettings__Enabled").GetString());
        Assert.False(environment.TryGetProperty("SmtpSettings__Password", out _));
        Assert.False(environment.TryGetProperty("SmtpSettings__Username", out _));
        Assert.False(environment.TryGetProperty("SmtpSettings__FromAddress", out _));
    }

    [Theory]
    [InlineData("docker-compose.yml")]
    [InlineData("docker-compose.e2e.yml")]
    public async Task DevelopmentCompose_PublishesServicesOnlyOnLoopback(string composeFile)
    {
        using var config = await ResolveComposeConfigAsync(composeFile);
        var services = config.RootElement.GetProperty("services");

        foreach (var service in services.EnumerateObject())
        {
            if (!service.Value.TryGetProperty("ports", out var ports))
                continue;

            foreach (var port in ports.EnumerateArray())
            {
                Assert.True(port.TryGetProperty("host_ip", out var hostIp),
                    $"{service.Name} publishes a port without an explicit loopback binding.");
                Assert.Equal("127.0.0.1", hostIp.GetString());
            }
        }
    }

    [Fact]
    public async Task ExistingSqlDatabase_MustBeOnlineBeforeMigrationStarts()
    {
        using var config = await ResolveComposeConfigAsync("docker-compose.yml");
        var sql = config.RootElement.GetProperty("services").GetProperty("sqlserver");
        var healthcheck = sql.GetProperty("healthcheck").GetProperty("test").GetRawText();

        Assert.Contains("PursuitDb", healthcheck);
        Assert.Contains("state_desc", healthcheck);
        Assert.Contains("-b", healthcheck);
    }

    private static async Task<JsonDocument> ResolveComposeConfigAsync(string composeFile)
    {
        var repositoryRoot = FindRepositoryRoot();
        var startInfo = new ProcessStartInfo("docker")
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("compose");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add(composeFile);
        startInfo.ArgumentList.Add("config");
        startInfo.ArgumentList.Add("--format");
        startInfo.ArgumentList.Add("json");
        startInfo.Environment["SA_PASSWORD"] = "ComposeBoundary1!";
        startInfo.Environment["JWT_SECRET"] = "compose-boundary-test-secret-at-least-32-bytes";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start Docker Compose.");
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.True(process.ExitCode == 0, $"docker compose config failed: {error}");
        return JsonDocument.Parse(output);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Pursuit.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate the Pursuit repository root.");
    }
}
