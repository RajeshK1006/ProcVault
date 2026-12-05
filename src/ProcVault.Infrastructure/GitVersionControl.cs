using LibGit2Sharp;
using ProcVault.Core;

namespace ProcVault.Infrastructure;

/// <summary>
/// Commits the vault folder with LibGit2Sharp, so the server needs no git installation.
/// </summary>
public sealed class GitVersionControl(string repositoryPath) : IVersionControl
{
    public void EnsureRepository()
    {
        if (!Repository.IsValid(repositoryPath))
        {
            Repository.Init(repositoryPath);
        }
    }

    public bool CommitAll(VaultCommit commit)
    {
        using var repo = new Repository(repositoryPath);

        // Stages new, modified and deleted files.
        Commands.Stage(repo, "*");

        var author = new Signature(commit.AuthorName, commit.AuthorEmail, commit.AuthoredAt);
        var committer = new Signature(commit.AuthorName, commit.AuthorEmail, DateTimeOffset.Now);

        try
        {
            repo.Commit(commit.Message, author, committer);
            return true;
        }
        catch (EmptyCommitException)
        {
            // Nothing changed on disk (e.g. a re-run after a crash). Not an error.
            return false;
        }
    }
}