using ProcVault.Core;

namespace ProcVault.Tests;

/// <summary>Catalog that returns whatever the test sets, or throws to simulate a database that's down.</summary>
internal sealed class FakeCatalog : ICatalogReader
{
    public IReadOnlyList<DbObject> Objects { get; set; } = [];
    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<DbObject>> ReadAsync(CancellationToken ct = default) =>
        Failure is null ? Task.FromResult(Objects) : Task.FromException<IReadOnlyList<DbObject>>(Failure);
}

/// <summary>Records commits instead of touching git.</summary>
internal sealed class FakeVersionControl : IVersionControl
{
    public List<VaultCommit> Commits { get; } = [];

    public void EnsureRepository() { }

    public bool CommitAll(VaultCommit commit)
    {
        Commits.Add(commit);
        return true;
    }
}

/// <summary>Records emails instead of sending them, or throws to simulate a mail server that's down.</summary>
internal sealed class RecordingNotifier : INotifier
{
    public List<EmailMessage> Sent { get; } = [];
    public Exception? Failure { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        Sent.Add(message);
        return Task.CompletedTask;
    }
}
