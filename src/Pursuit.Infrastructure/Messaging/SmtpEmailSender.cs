using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using MimeKit;

namespace Pursuit.Infrastructure.Messaging;

public sealed class SmtpEmailSender(IConfiguration configuration) : IEmailSender
{
    public async Task SendAsync(string recipient, string subject, string body,
        CancellationToken cancellationToken)
    {
        using var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attemptTimeout.CancelAfter(TimeSpan.FromSeconds(90));
        var attemptToken = attemptTimeout.Token;
        var security = configuration["SmtpSettings:Security"] switch
        {
            "StartTls" => SecureSocketOptions.StartTls,
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            _ => throw new InvalidOperationException("SMTP requires an explicit TLS security mode.")
        };

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(Require("FromAddress")));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient { Timeout = 30000 };
        await client.ConnectAsync(
            Require("Host"),
            int.Parse(Require("Port")),
            security,
            attemptToken);
        await client.AuthenticateAsync(
            Require("Username"),
            Require("Password"),
            attemptToken);
        await client.SendAsync(message, attemptToken);
        try
        {
            await client.DisconnectAsync(true, attemptToken);
        }
        catch
        {
            // DATA was already accepted. A failed QUIT must not cause a resend.
        }
    }

    private string Require(string name) =>
        configuration[$"SmtpSettings:{name}"] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"SmtpSettings:{name} is required.");
}
