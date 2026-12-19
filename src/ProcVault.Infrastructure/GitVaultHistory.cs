using LibGit2Sharp;
using ProcVault.Core;

namespace ProcVault.Infrastructure;

/// <summary>
/// Reads the vault's git history with LibGit2Sharp. Read-only: it never stages, commits or checks out,
/// so it is safe to use while the Worker is committing to the same repository.
/// </summary>
/// <remarks>
/// A Repository is opened per call: it's cheap, and it means every call sees the Worker's latest commits.
/// </remarks>
public sealed class GitVaultHistory(string repositoryPath) : IVaultHistory
{
    public bool Exists => Repository.IsValid(repositoryPath);

    public IReadOnlyList<VaultDatabase> ListDatabases()
    {
        using var repo = new Repository(repositoryPath);
        var root = repo.Head.Tip?.Tree;
        if (root is null)
        {
            return [];
        }

        var databases = new List<VaultDatabase>();
        foreach (var server in Folders(root))
        {
            foreach (var database in Folders((Tree)server.Target))
            {
                var count = SqlFiles((Tree)database.Target, $"{server.Name}/{database.Name}").Count();
                databases.Add(new VaultDatabase(server.Name, database.Name, count));
            }
        }

        return databases;
    }

    public IReadOnlyList<VaultObject> ListObjects(string server, string database)
    {
        using var repo = new Repository(repositoryPath);
        var folder = repo.Head.Tip?[$"{server}/{database}"];
        if (folder is null || folder.TargetType != TreeEntryTargetType.Tree)
        {
            return [];
        }

        return SqlFiles((Tree)folder.Target, $"{server}/{database}")
            .Select(VaultPaths.TryParse)
            .OfType<VaultObject>()
            .OrderBy(o => o.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.TypeName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<ObjectVersion> GetHistory(string path)
    {
        using var repo = new Repository(repositoryPath);
        if (repo.Head.Tip is null)
        {
            return [];
        }

        // QueryBy(path) walks the history of one file and follows renames; each entry carries the
        // file's path in that commit, which is what GetContent needs for versions before a rename.
        return repo.Commits.QueryBy(path)
            .Select(entry => ToVersion(entry.Commit, entry.Path))
            .ToList();
    }

    public string? GetContent(string path, string sha)
    {
        using var repo = new Repository(repositoryPath);
        var commit = repo.Lookup<Commit>(sha);
        var entry = commit?[path];

        return entry?.TargetType == TreeEntryTargetType.Blob
            ? ((Blob)entry.Target).GetContentText()
            : null;
    }

    private static ObjectVersion ToVersion(Commit commit, string path)
    {
        var parsed = CommitMessageParser.Parse(commit.Message);
        return new ObjectVersion(
            commit.Sha,
            path,
            commit.Author.Name,
            commit.Author.When,
            commit.MessageShort,
            parsed.Kind,
            parsed.Source,
            parsed.AuditEventId,
            parsed.Host,
            parsed.Program);
    }

    /// <summary>Sub-folders, skipping dot-folders such as .procvault (git-ignored anyway).</summary>
    private static IEnumerable<TreeEntry> Folders(Tree tree) =>
        tree.Where(e => e.TargetType == TreeEntryTargetType.Tree && !e.Name.StartsWith('.'));

    /// <summary>All .sql files under a folder, as vault-relative paths with forward slashes.</summary>
    private static IEnumerable<string> SqlFiles(Tree tree, string prefix)
    {
        foreach (var entry in tree)
        {
            var path = $"{prefix}/{entry.Name}";

            if (entry.TargetType == TreeEntryTargetType.Tree)
            {
                foreach (var file in SqlFiles((Tree)entry.Target, path))
                {
                    yield return file;
                }
            }
            else if (entry.TargetType == TreeEntryTargetType.Blob && entry.Name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            {
                yield return path;
            }
        }
    }
}