namespace Pursuit.Domain.Exceptions;

/// <summary>
/// The record changed after the caller read it. The message is safe to show to the caller.
/// </summary>
public sealed class ConflictException : Exception
{
    public ConflictException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
