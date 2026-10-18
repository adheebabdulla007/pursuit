namespace Pursuit.Application.Interfaces;

public enum AuthAttemptDecision
{
    Allowed,
    Throttled,
    Unavailable
}

public interface IAuthAttemptLimiter
{
    Task<AuthAttemptDecision> CheckLoginAsync(string email, string source, CancellationToken cancellationToken);
    Task<AuthAttemptDecision> ReleaseSuccessfulLoginAsync(string email, string source, CancellationToken cancellationToken);
}
