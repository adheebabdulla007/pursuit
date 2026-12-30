using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pursuit.API.Middleware;
using Pursuit.Domain.Exceptions;

namespace Pursuit.IntegrationTests.Middleware;

public sealed class ExceptionMiddlewareTests
{
    public static TheoryData<Exception, int, string> Mappings => new()
    {
        { new BusinessRuleException("Already applied."), 400, "Already applied." },
        { new InvalidRequestException("Page must be at least 1."), 400, "Page must be at least 1." },
        { new KeyNotFoundException("Job not found."), 404, "Job not found." },
        { new ConflictException("Changed elsewhere.", new Exception("db detail")), 409, "Changed elsewhere." },
        { new ForbiddenAccessException("Not yours."), 403, "Not yours." },
        { new BadHttpRequestException("Raw server detail.", 413), 413, "The request could not be read." },
        { new InvalidOperationException("Sequence contains no elements"), 500, "An unexpected error occurred." },
        { new ArgumentNullException("internalParameter"), 500, "An unexpected error occurred." }
    };

    [Theory]
    [MemberData(nameof(Mappings))]
    public async Task Exception_IsMappedWithoutLeakingInternalMessages(
        Exception exception, int expectedStatus, string expectedMessage)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await Middleware(exception).InvokeAsync(context);

        context.Response.StatusCode.Should().Be(expectedStatus);
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        body.RootElement.GetProperty("message").GetString().Should().Be(expectedMessage);
        body.RootElement.GetProperty("details").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AbortedRequest_WritesNoErrorResponse()
    {
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(canceled: true) };
        context.Response.Body = new MemoryStream();

        await Middleware(new OperationCanceledException()).InvokeAsync(context);

        context.Response.Body.Length.Should().Be(0);
    }

    private static ExceptionMiddleware Middleware(Exception exception) =>
        new(_ => throw exception, NullLogger<ExceptionMiddleware>.Instance, new ProductionEnvironment());

    private sealed class ProductionEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Pursuit.API";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
