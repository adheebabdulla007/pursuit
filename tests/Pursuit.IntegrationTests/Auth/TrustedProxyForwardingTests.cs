using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Pursuit.IntegrationTests.Auth;

public sealed class TrustedProxyForwardingTests
{
    [Theory]
    [InlineData("10.0.0.1", "203.0.113.10")]
    [InlineData("10.0.0.2", "10.0.0.2")]
    public async Task ForwardedClientIp_IsUsedOnlyFromKnownProxy(string remoteIp, string expectedIp)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor,
            ForwardLimit = 1
        };
        options.KnownProxies.Add(IPAddress.Parse("10.0.0.1"));
        var middleware = new ForwardedHeadersMiddleware(
            _ => Task.CompletedTask,
            NullLoggerFactory.Instance,
            Options.Create(options));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.10";

        await middleware.Invoke(context);

        Assert.Equal(IPAddress.Parse(expectedIp), context.Connection.RemoteIpAddress);
    }
}
