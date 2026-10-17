using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Pursuit.Application.Messages;
using Pursuit.Infrastructure.Messaging;
using Pursuit.Infrastructure.Persistence;
using System.Text;

namespace Pursuit.IntegrationTests.Messaging;

[Collection("Integration Tests")]
public sealed class ApplicationEmailDeliveryTests(CustomWebApplicationFactory factory)
{
    [Theory]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    public void MalformedBrokerPayload_IsRejectedWithoutThrowing(string payload)
    {
        var act = () => ApplicationSubmittedMessageParser.TryParse(
            Encoding.UTF8.GetBytes(payload), out _);

        act.Should().NotThrow();
        act().Should().BeFalse();
    }

    [Fact]
    public async Task SmtpTransport_RejectsOpportunisticTlsModeBeforeConnecting()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SmtpSettings:Security"] = "Auto" }).Build();
        var sender = new SmtpEmailSender(configuration);

        var act = () => sender.SendAsync("recipient@example.test", "Subject", "Body", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*explicit TLS security mode*");
    }

    [Fact]
    public async Task Submission_SendsDistinctNotices_AndRedeliveryDoesNotResend()
    {
        _ = factory.Server;
        var sender = new RecordingSender();
        var message = NewMessage();

        await ProcessAsync(message, sender);
        await ProcessAsync(message, sender);

        sender.Messages.Should().HaveCount(2);
        sender.Messages.Select(sent => sent.Recipient)
            .Should().BeEquivalentTo([message.ApplicantEmail, message.EmployerEmail]);
        sender.Messages[0].Body.Should().NotBe(sender.Messages[1].Body);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var records = await db.NotificationDeliveries.AsNoTracking()
            .Where(delivery => delivery.EventId == message.EventId).ToListAsync();
        records.Should().HaveCount(2);
        records.Should().OnlyContain(record => record.Status == "Sent");
    }

    [Fact]
    public async Task MissingRecipient_IsRecordedAsFailedWithoutSendingOtherRecipientTwice()
    {
        _ = factory.Server;
        var sender = new RecordingSender();
        var message = NewMessage(employerEmail: "");

        await ProcessAsync(message, sender);
        await ProcessAsync(message, sender);

        sender.Messages.Should().ContainSingle(sent => sent.Recipient == message.ApplicantEmail);
        using var scope = factory.Services.CreateScope();
        var records = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .NotificationDeliveries.AsNoTracking()
            .Where(delivery => delivery.EventId == message.EventId).ToListAsync();
        records.Should().ContainSingle(record => record.RecipientKind == "Employer" && record.Status == "Failed");
    }

    [Fact]
    public async Task SmtpFailure_IsRecordedAndReturnedForBoundedConsumerRetry()
    {
        _ = factory.Server;
        var sender = new RecordingSender { Failure = new IOException("SMTP unavailable") };
        var message = NewMessage();

        var act = () => ProcessAsync(message, sender);

        await act.Should().ThrowAsync<IOException>();
        sender.Attempts.Should().Be(1);
        using var scope = factory.Services.CreateScope();
        var record = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .NotificationDeliveries.AsNoTracking()
            .SingleAsync(delivery => delivery.EventId == message.EventId && delivery.RecipientKind == "Employer");
        record.Status.Should().Be("Failed");
        record.LastError.Should().Be(nameof(IOException));
    }

    private async Task ProcessAsync(ApplicationSubmittedMessage message, RecordingSender sender)
    {
        using var scope = factory.Services.CreateScope();
        var processor = new ApplicationEmailDeliveryProcessor(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(), sender);
        await processor.ProcessAsync(message, CancellationToken.None);
    }

    private static ApplicationSubmittedMessage NewMessage(string employerEmail = "employer@example.test") => new()
    {
        EventId = Guid.NewGuid(),
        ApplicationId = Guid.NewGuid(),
        ApplicantEmail = "applicant@example.test",
        EmployerEmail = employerEmail,
        ApplicantName = "Applicant Name",
        JobTitle = "Job Title",
        CompanyName = "Company Name"
    };

    private sealed class RecordingSender : IEmailSender
    {
        public List<(string Recipient, string Subject, string Body)> Messages { get; } = [];
        public Exception? Failure { get; init; }
        public int Attempts { get; private set; }

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Failure is not null) throw Failure;
            Messages.Add((recipient, subject, body));
            return Task.CompletedTask;
        }
    }
}
