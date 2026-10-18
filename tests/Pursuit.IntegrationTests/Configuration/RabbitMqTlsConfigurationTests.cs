using System.Net.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pursuit.Infrastructure;
using RabbitMQ.Client;

namespace Pursuit.IntegrationTests.Configuration;

public sealed class RabbitMqTlsConfigurationTests
{
    [Fact]
    public void Infrastructure_EnablesBrokerTlsWithCertificateValidation()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=Pursuit;Trusted_Connection=True;",
                ["RedisSettings:ConnectionString"] = "localhost:6379",
                ["RabbitMqSettings:Host"] = "broker.example.com",
                ["RabbitMqSettings:Port"] = "5671",
                ["RabbitMqSettings:Username"] = "pursuit",
                ["RabbitMqSettings:Password"] = "test-only",
                ["RabbitMqSettings:UseTls"] = "true",
                ["RabbitMqSettings:ServerName"] = "broker.example.com"
            }).Build();

        using var provider = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
        var factory = Assert.IsType<ConnectionFactory>(provider.GetRequiredService<IConnectionFactory>());

        Assert.True(factory.Ssl.Enabled);
        Assert.Equal("broker.example.com", factory.Ssl.ServerName);
        Assert.Equal(SslPolicyErrors.None, factory.Ssl.AcceptablePolicyErrors);
    }
}
