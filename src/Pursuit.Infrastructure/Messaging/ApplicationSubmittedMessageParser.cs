using System.Text.Json;
using Pursuit.Application.Messages;

namespace Pursuit.Infrastructure.Messaging;

public static class ApplicationSubmittedMessageParser
{
    public static bool TryParse(ReadOnlySpan<byte> payload, out ApplicationSubmittedMessage? message)
    {
        try
        {
            message = JsonSerializer.Deserialize<ApplicationSubmittedMessage>(payload);
            return message is not null && message.EventId != Guid.Empty;
        }
        catch (JsonException)
        {
            message = null;
            return false;
        }
    }
}
