namespace ProcVault.Core;

/// <summary>A database that has a folder in the vault.</summary>
public sealed record VaultDatabase(string Server, string Database, int ObjectCount);

/// <summary>One object file in the vault, as it exists in the latest commit.</summary>
public sealed record VaultObject(string Path, string Server, string Database, string Schema, string Name, string TypeName);

/// <summary>Where a version came from.</summary>
public enum ChangeSource
{
    Unknown,
    Baseline,
    Snapshot,
    Event,
}

/// <summary>One commit in an object's history, with what ProcVault wrote into the commit message.</summary>
/// <param name="Path">The file's path in that commit. It differs from today's path when the object was renamed since.</param>
/// <param name="Author">The SQL login in event mode; "ProcVault" for snapshots and baselines.</param>
public sealed record ObjectVersion(
    string Sha,
    string Path,
    string Author,
    DateTimeOffset AuthoredAt,
    string Subject,
    ChangeKind? Kind,
    ChangeSource Source,
    long? AuditEventId,
    string? Host,
    string? Program);

/// <summary>
/// Read-only access to the vault's history. Implemented with LibGit2Sharp in Infrastructure.
/// Nothing here can change the vault or the database.
/// </summary>
public interface IVaultHistory
{
    /// <summary>False when the vault folder doesn't exist or isn't a git repository yet.</summary>
    bool Exists { get; }

    IReadOnlyList<VaultDatabase> ListDatabases();

    IReadOnlyList<VaultObject> ListObjects(string server, string database);

    /// <summary>Commits that changed the file, newest first. Follows renames.</summary>
    IReadOnlyList<ObjectVersion> GetHistory(string path);

    /// <summary>The file's text at a commit, or null when the file doesn't exist in that commit (e.g. after a DROP).</summary>
    string? GetContent(string path, string sha);
}