using System.Diagnostics;

namespace Pursuit.IntegrationTests.Deployment;

public sealed class DockerBuildContextTests
{
    [Fact]
    public async Task ApiBuildContext_ExcludesEnvironmentSettingsButKeepsBaseSettings()
    {
        var root = FindRepositoryRoot();
        var context = Path.Combine(Path.GetTempPath(), $"pursuit-context-{Guid.NewGuid():N}");
        var tag = $"pursuit-context-test:{Guid.NewGuid():N}";
        Directory.CreateDirectory(Path.Combine(context, "src", "Pursuit.API"));

        try
        {
            File.Copy(Path.Combine(root, ".dockerignore"), Path.Combine(context, ".dockerignore"));
            var settings = Path.Combine(context, "src", "Pursuit.API");
            File.WriteAllText(Path.Combine(settings, "appsettings.json"), "{}");
            foreach (var environment in new[] { "Development", "E2E", "Production" })
                File.WriteAllText(Path.Combine(settings, $"appsettings.{environment}.json"), "{}");

            using var build = new Process();
            build.StartInfo = new ProcessStartInfo("docker")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            build.StartInfo.ArgumentList.Add("build");
            build.StartInfo.ArgumentList.Add("--file");
            build.StartInfo.ArgumentList.Add("-");
            build.StartInfo.ArgumentList.Add("--tag");
            build.StartInfo.ArgumentList.Add(tag);
            build.StartInfo.ArgumentList.Add(context);
            build.Start();
            await build.StandardInput.WriteAsync("""
                FROM mcr.microsoft.com/dotnet/aspnet:10.0
                COPY . /scan
                RUN test -f /scan/src/Pursuit.API/appsettings.json \
                    && test ! -e /scan/src/Pursuit.API/appsettings.Development.json \
                    && test ! -e /scan/src/Pursuit.API/appsettings.E2E.json \
                    && test ! -e /scan/src/Pursuit.API/appsettings.Production.json
                """);
            build.StandardInput.Close();
            var output = await build.StandardOutput.ReadToEndAsync();
            var error = await build.StandardError.ReadToEndAsync();
            await build.WaitForExitAsync();
            Assert.True(build.ExitCode == 0, $"Docker context included private settings: {output}\n{error}");
        }
        finally
        {
            if (Directory.Exists(context))
                Directory.Delete(context, recursive: true);

            using var cleanup = Process.Start(new ProcessStartInfo("docker")
            {
                ArgumentList = { "image", "rm", tag },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            if (cleanup is not null)
                await cleanup.WaitForExitAsync();
        }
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
