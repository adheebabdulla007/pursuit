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

        using var client = new SmtpClient();
        await client.ConnectAsync(
            Require("Host"),
            int.Parse(Require("Port")),
            security,
            cancellationToken);
        await client.AuthenticateAsync(
            Require("Username"),
            Require("Password"),
            cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    private string Require(string name) =>
        configuration[$"SmtpSettings:{name}"] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"SmtpSettings:{name} is required.");
}
