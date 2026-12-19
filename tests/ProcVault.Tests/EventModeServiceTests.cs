using Microsoft.Extensions.Logging.Abstractions;
using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public sealed class EventModeServiceTests : IDisposable
{
    private readonly string _vaultPath = Path.Combine(Path.GetTempPath(), "procvault-events-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCatalog _catalog = new();
    private readonly FakeDdlEventSource _audit = new();
    private readonly DiskVersionControl _git;
    private readonly VaultStore _vault;
    private readonly EventModeService _service;

    private const string ProcAPath = "localhost/ProcVaultDemo/dbo/Procedures/usp_A.sql";

    public EventModeServiceTests()
    {
        _vault = new VaultStore(_vaultPath);
        _git = new DiskVersionControl(_vaultPath);
        var clock = new FixedTimeProvider(new DateTimeOffset(T0.AddHours(1)));
        var snapshot = new SnapshotService(_catalog, _vault, _git, clock, NullLogger<SnapshotService>.Instance);
        _service = new EventModeService(_audit, snapshot, _vault, _git, NullLogger<EventModeService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_vaultPath))
        {
            Directory.Delete(_vaultPath, recursive: true);
        }
    }

    /// <summary>First run with usp_A = "SELECT 1"; leaves the service past its baseline.</summary>
    private async Task BaselineAsync()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);
    }

    [Fact]
    public async Task FirstRun_IsBaseline_AndSkipsAuditRowsThatAlreadyExist()
    {
        _audit.Add("CREATE_PROCEDURE", "usp_A", @"DOMAIN\old", "SELECT 1");
        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\old", "SELECT 1");

        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        var result = await _service.RunAsync(Target);

        Assert.True(result.Snapshot.IsBaseline);
        Assert.Empty(result.AllChanges);
        Assert.Single(_git.Commits);
        Assert.Equal(2, _vault.LoadState(Target)!.LastEventId);
    }

    [Fact]
    public async Task TwoAltersBetweenRuns_GiveTwoCommits_EachAuthoredByItsLogin()
    {
        await BaselineAsync();

        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\dev1", "SELECT 2");
        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\dev2", "SELECT 3");
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 3", T0.AddMinutes(5))];

        var result = await _service.RunAsync(Target);

        Assert.Equal(2, result.EventChanges.Count);
        Assert.Equal(new[] { @"DOMAIN\dev1", @"DOMAIN\dev2" }, _git.Commits.Skip(1).Select(c => c.AuthorName).ToArray());
        Assert.Equal("SELECT 3\n", _vault.ReadFile(ProcAPath));
    }

    [Fact]
    public async Task SafetyNetSnapshot_DoesNotRecommitWhatEventsAlreadyCommitted()
    {
        await BaselineAsync();

        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\dev1", "SELECT 2");
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5))];

        var result = await _service.RunAsync(Target);

        Assert.Single(result.EventChanges);
        Assert.Empty(result.Snapshot.Changes);
        Assert.Single(result.AllChanges);
        Assert.Equal(2, _git.Commits.Count);
    }

    [Fact]
    public async Task CreateThenDropBetweenRuns_GivesTwoCommits_AndNoFileLeft()
    {
        await BaselineAsync();

        _audit.Add("CREATE_PROCEDURE", "usp_Temp", "report_user", "SELECT 42");
        _audit.Add("DROP_PROCEDURE", "usp_Temp", "report_user", "DROP PROCEDURE dbo.usp_Temp");

        var result = await _service.RunAsync(Target);

        Assert.Equal(new[] { ChangeKind.Added, ChangeKind.Dropped }, result.EventChanges.Select(c => c.Kind).ToArray());
        Assert.All(result.EventChanges, c => Assert.Equal("report_user", c.ChangedBy));
        Assert.False(_vault.FileExists("localhost/ProcVaultDemo/dbo/Procedures/usp_Temp.sql"));
    }

    [Fact]
    public async Task Rename_MovesTheFile_AndRecordsOldAndNewName()
    {
        await BaselineAsync();

        _audit.Add("RENAME", "usp_A", @"DOMAIN\dev1", "EXEC sp_rename 'dbo.usp_A', 'usp_B'", newName: "usp_B");
        _catalog.Objects = [Proc(1, "usp_B", "SELECT 1")];

        var result = await _service.RunAsync(Target);

        var change = Assert.Single(result.AllChanges);
        Assert.Equal(ChangeKind.Renamed, change.Kind);
        Assert.Equal("[dbo].[usp_A]", change.PreviousFullName);
        Assert.False(_vault.FileExists(ProcAPath));
        Assert.Equal("SELECT 1\n", _vault.ReadFile("localhost/ProcVaultDemo/dbo/Procedures/usp_B.sql"));
    }

    [Fact]
    public async Task EncryptedObject_WritesPlaceholder_NeverText()
    {
        await BaselineAsync();

        _audit.Add("CREATE_PROCEDURE", "usp_Secret", @"DOMAIN\dev1", text: null);

        await _service.RunAsync(Target);

        Assert.StartsWith("-- [dbo].[usp_Secret] is encrypted",
            _vault.ReadFile("localhost/ProcVaultDemo/dbo/Procedures/usp_Secret.sql"));
    }

    [Fact]
    public async Task NextRun_ContinuesAfterLastEvent_WithoutRepeatingAnything()
    {
        await BaselineAsync();
        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\dev1", "SELECT 2");
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5))];
        await _service.RunAsync(Target);

        var again = await _service.RunAsync(Target);

        Assert.Empty(again.AllChanges);
        Assert.Equal(0, again.EventsProcessed);
        Assert.Equal(1, _vault.LoadState(Target)!.LastEventId);
    }

    [Fact]
    public async Task UntrackedObjectTypes_AreSkipped_ButTheBookmarkMovesOn()
    {
        await BaselineAsync();

        _audit.Add("RENAME", "Orders", @"DOMAIN\dev1", newName: "OrdersOld", objectType: "TABLE");

        var result = await _service.RunAsync(Target);

        Assert.Empty(result.EventChanges);
        Assert.Equal(1, result.EventsProcessed);
        Assert.Equal(1, _vault.LoadState(Target)!.LastEventId);
    }

    [Fact]
    public async Task AuditTableMissing_FallsBackToSnapshot_AndReportsHealth()
    {
        await BaselineAsync();

        _audit.Health = AuditHealth.TableMissing;
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5))];

        var result = await _service.RunAsync(Target);

        Assert.Equal(AuditHealth.TableMissing, result.Health);
        Assert.Empty(result.EventChanges);
        var change = Assert.Single(result.AllChanges);
        Assert.Null(change.ChangedBy);
    }

    [Fact]
    public async Task AlterStatement_IsStoredLikeSqlServer_SoTheSafetyNetFindsNothing()
    {
        _catalog.Objects = [Proc(1, "usp_A", "CREATE PROCEDURE dbo.usp_A AS SELECT 1")];
        await _service.RunAsync(Target);

        // The trigger records what was typed; sys.sql_modules stores ALTER as CREATE.
        _audit.Add("ALTER_PROCEDURE", "usp_A", @"DOMAIN\dev1", "ALTER PROCEDURE dbo.usp_A AS SELECT 2");
        _catalog.Objects = [Proc(1, "usp_A", "CREATE PROCEDURE dbo.usp_A AS SELECT 2", T0.AddMinutes(5))];

        var result = await _service.RunAsync(Target);

        Assert.Single(result.EventChanges);
        Assert.Empty(result.Snapshot.Changes);
        Assert.Equal(2, _git.Commits.Count);
    }
}