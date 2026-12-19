using Microsoft.Extensions.Logging.Abstractions;
using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public sealed class SnapshotCycleTests : IDisposable
{
    private readonly string _vaultPath = Path.Combine(Path.GetTempPath(), "procvault-cycle-" + Guid.NewGuid().ToString("N"));
    private readonly FakeVersionControl _git = new();
    private readonly RecordingNotifier _notifier = new();
    private readonly TimeProvider _clock = new FixedTimeProvider(new DateTimeOffset(T0.AddHours(1)));

    private readonly FakeCatalog _demoCatalog = new();
    private readonly FakeCatalog _plantCatalog = new();
    private readonly SnapshotCycle _cycle;

    public SnapshotCycleTests()
    {
        var vault = new VaultStore(_vaultPath);

        MonitoredDatabase Db(string name, bool production, string database, FakeCatalog catalog) =>
            new(name, production, new DatabaseTarget("localhost", database),
                new SnapshotService(catalog, vault, _git, _clock, NullLogger<SnapshotService>.Instance));

        _cycle = new SnapshotCycle(
            [Db("Demo", false, "ProcVaultDemo", _demoCatalog), Db("Plant", true, "ManufacturingPlant", _plantCatalog)],
            _notifier, _clock, TimeSpan.FromSeconds(60), NullLogger<SnapshotCycle>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_vaultPath))
        {
            Directory.Delete(_vaultPath, recursive: true);
        }
    }

    [Fact]
    public async Task FirstCycle_IsBaselineForEveryDatabase_AndSendsNoEmail()
    {
        _demoCatalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        _plantCatalog.Objects = [Proc(1, "usp_B", "SELECT 1")];

        var summary = await _cycle.RunAsync();

        Assert.Equal(new CycleSummary(Succeeded: 2, Failed: 0, EmailsSent: 0), summary);
        Assert.Empty(_notifier.Sent);
        Assert.Equal(2, _git.Commits.Count);
    }

    [Fact]
    public async Task Changes_SendOneDigestPerDatabase()
    {
        _demoCatalog.Objects = [Proc(1, "usp_A", "SELECT 1"), Proc(2, "usp_C", "SELECT 1")];
        _plantCatalog.Objects = [Proc(1, "usp_B", "SELECT 1")];
        await _cycle.RunAsync();

        _demoCatalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5)), Proc(2, "usp_C", "SELECT 2", T0.AddMinutes(6))];
        var summary = await _cycle.RunAsync();

        Assert.Equal(1, summary.EmailsSent);
        var email = Assert.Single(_notifier.Sent);
        Assert.Equal("[ProcVault] Demo: 2 changes", email.Subject);
    }

    [Fact]
    public async Task OneDatabaseDown_DoesNotStopTheOthers()
    {
        _demoCatalog.Failure = new InvalidOperationException("server not found");
        _plantCatalog.Objects = [Proc(1, "usp_B", "SELECT 1")];
        await _cycle.RunAsync();

        _plantCatalog.Objects = [Proc(1, "usp_B", "SELECT 2", T0.AddMinutes(5))];
        var summary = await _cycle.RunAsync();

        Assert.Equal(new CycleSummary(Succeeded: 1, Failed: 1, EmailsSent: 1), summary);
        Assert.StartsWith("[ProcVault] PROD Plant", Assert.Single(_notifier.Sent).Subject);
    }

    [Fact]
    public async Task MailServerDown_DoesNotThrow_AndChangesAreStillCommitted()
    {
        _demoCatalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _cycle.RunAsync();

        _notifier.Failure = new IOException("connection refused");
        _demoCatalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5))];
        var summary = await _cycle.RunAsync();

        Assert.Equal(0, summary.EmailsSent);
        Assert.StartsWith("ALTER [dbo].[usp_A]", _git.Commits.Last().Message);
    }

    [Fact]
    public async Task Cancellation_StopsTheCycle()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _cycle.RunAsync(cts.Token));
    }

    [Fact]
    public async Task BrokenAudit_IsEmailedOnce_ThenRestored()
    {
        var vault = new VaultStore(_vaultPath);
        var catalog = new FakeCatalog { Objects = [Proc(1, "usp_A", "SELECT 1")] };
        var audit = new FakeDdlEventSource();
        var git = new DiskVersionControl(_vaultPath);
        var snapshot = new SnapshotService(catalog, vault, git, _clock, NullLogger<SnapshotService>.Instance);
        var events = new EventModeService(audit, snapshot, vault, git, NullLogger<EventModeService>.Instance);
        var cycle = new SnapshotCycle(
            [new MonitoredDatabase("Plant", true, new DatabaseTarget("localhost", "ManufacturingPlant"), snapshot, events)],
            _notifier, _clock, TimeSpan.FromSeconds(60), NullLogger<SnapshotCycle>.Instance);

        await cycle.RunAsync();                                   // healthy baseline: no email
        audit.Health = AuditHealth.TriggerMissing;
        await cycle.RunAsync();                                   // broken: one alert
        await cycle.RunAsync();                                   // still broken: no repeat
        audit.Health = AuditHealth.Ok;
        await cycle.RunAsync();                                   // fixed: one "restored"

        Assert.Equal(
            new[] { "[ProcVault] PROD Plant: audit trigger missing", "[ProcVault] PROD Plant: audit restored" },
            _notifier.Sent.Select(m => m.Subject).ToArray());
    }
}
