namespace Pursuit.Domain.Exceptions;

/// <summary>
/// The caller supplied an unacceptable value. The message is safe to show to the caller.
/// </summary>
public sealed class InvalidRequestException : ArgumentException
{
    public InvalidRequestException(string message) : base(message)
    {
    }
}
