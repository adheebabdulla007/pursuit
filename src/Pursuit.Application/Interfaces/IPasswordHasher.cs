namespace Pursuit.Application.Interfaces;

public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Pass null when no account exists: the same work is done and false is returned,
    /// so response time does not reveal which emails are registered.
    /// </summary>
    bool Verify(string password, string? hash);

    /// <summary>True when the hash was made with weaker settings than new passwords use.</summary>
    bool NeedsRehash(string hash);
}
