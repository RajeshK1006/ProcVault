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


/// <summary>
/// Behaves like real git: commits only when a file in the vault actually changed since the last commit.
/// Event mode relies on this to avoid committing the same change twice.
/// </summary>
internal sealed class DiskVersionControl(string root) : IVersionControl
{
    private string? _lastFingerprint;

    public List<VaultCommit> Commits { get; } = [];

    public void EnsureRepository() { }

    public bool CommitAll(VaultCommit commit)
    {
        var fingerprint = Fingerprint();
        if (fingerprint == _lastFingerprint)
        {
            return false; // nothing changed on disk: real git would throw EmptyCommitException
        }

        _lastFingerprint = fingerprint;
        Commits.Add(commit);
        return true;
    }

    private string Fingerprint()
    {
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".procvault" + Path.DirectorySeparatorChar))
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => Path.GetRelativePath(root, f) + "=" + File.ReadAllText(f));

        return string.Join("\n", files);
    }
}

/// <summary>An in-memory audit table.</summary>
internal sealed class FakeDdlEventSource : IDdlEventSource
{
    public List<DdlEvent> Rows { get; } = [];
    public AuditHealth Health { get; set; } = AuditHealth.Ok;

    public Task<AuditHealth> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(Health);

    public Task<long> GetLastIdAsync(CancellationToken ct = default) =>
        Task.FromResult(Rows.Count == 0 ? 0L : Rows.Max(r => r.Id));

    public Task<IReadOnlyList<DdlEvent>> ReadAfterAsync(long afterId, int maxCount, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DdlEvent>>(Rows.Where(r => r.Id > afterId).OrderBy(r => r.Id).Take(maxCount).ToList());

    /// <summary>Adds one audit row with the next Id, like the trigger would.</summary>
    public void Add(string eventType, string name, string login, string? text = null, string? newName = null, string objectType = "PROCEDURE") =>
        Rows.Add(new DdlEvent(
            Id: Rows.Count + 1,
            EventTimeUtc: TestData.T0.AddMinutes(Rows.Count + 1),
            EventType: eventType,
            SchemaName: "dbo",
            ObjectName: name,
            ObjectType: objectType,
            NewObjectName: newName,
            LoginName: login,
            HostName: "DEVBOX",
            ProgramName: "Microsoft SQL Server Management Studio",
            CommandText: text));
}
