namespace ProcVault.Core;

public sealed record VaultCommit(string Message, string AuthorName, string AuthorEmail, DateTimeOffset AuthoredAt);

/// <summary>Version control for the vault folder. Implemented with LibGit2Sharp in Infrastructure.</summary>
public interface IVersionControl
{
    void EnsureRepository();

    /// <summary>Stages everything in the vault and commits. Returns false when there was nothing to commit.</summary>
    bool CommitAll(VaultCommit commit);
}