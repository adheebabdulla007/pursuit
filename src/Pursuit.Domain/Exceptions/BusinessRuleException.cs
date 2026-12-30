namespace Pursuit.Domain.Exceptions;

/// <summary>
/// The request is well formed but a business rule rejects it. The message is safe to show to the caller.
/// A plain <see cref="InvalidOperationException"/> stays reserved for programming and framework faults.
/// </summary>
public sealed class BusinessRuleException : InvalidOperationException
{
    public BusinessRuleException(string message) : base(message)
    {
    }

    public BusinessRuleException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
