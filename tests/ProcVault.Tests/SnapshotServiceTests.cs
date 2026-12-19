using Microsoft.Extensions.Logging.Abstractions;
using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public sealed class SnapshotServiceTests : IDisposable
{
    private readonly string _vaultPath = Path.Combine(Path.GetTempPath(), "procvault-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeCatalog _catalog = new();
    private readonly FakeVersionControl _git = new();
    private readonly VaultStore _vault;
    private readonly SnapshotService _service;

    public SnapshotServiceTests()
    {
        _vault = new VaultStore(_vaultPath);
        _service = new SnapshotService(_catalog, _vault, _git,
            new FixedTimeProvider(new DateTimeOffset(T0.AddHours(1))), NullLogger<SnapshotService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_vaultPath))
        {
            Directory.Delete(_vaultPath, recursive: true);
        }
    }

    private const string ProcAPath = "localhost/ProcVaultDemo/dbo/Procedures/usp_A.sql";

    [Fact]
    public async Task FirstRun_IsBaseline_OneCommit_AllFilesWritten()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1"), Proc(2, "usp_Secret", null)];

        var result = await _service.RunAsync(Target);

        Assert.True(result.IsBaseline);
        Assert.Empty(result.Changes);
        Assert.Single(_git.Commits);
        Assert.StartsWith("Baseline localhost/ProcVaultDemo: 2 objects", _git.Commits[0].Message);
        Assert.Equal("SELECT 1\n", _vault.ReadFile(ProcAPath));
        Assert.StartsWith("-- [dbo].[usp_Secret] is encrypted",
            _vault.ReadFile("localhost/ProcVaultDemo/dbo/Procedures/usp_Secret.sql"));
    }

    [Fact]
    public async Task SecondRun_WithoutChanges_MakesNoCommits()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        var result = await _service.RunAsync(Target);

        Assert.False(result.IsBaseline);
        Assert.Empty(result.Changes);
        Assert.Single(_git.Commits);
    }

    [Fact]
    public async Task Alter_CommitsOnce_DatedWhenSqlServerChangedIt()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        var modified = T0.AddMinutes(30);
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 2", modified)];
        var result = await _service.RunAsync(Target);

        Assert.Equal(ChangeKind.Modified, Assert.Single(result.Changes).Kind);
        Assert.Equal(2, _git.Commits.Count);
        Assert.StartsWith("ALTER [dbo].[usp_A]", _git.Commits[1].Message);
        Assert.Equal(new DateTimeOffset(modified), _git.Commits[1].AuthoredAt);
        Assert.Equal("SELECT 2\n", _vault.ReadFile(ProcAPath));
    }

    [Fact]
    public async Task WhitespaceOnlyAlter_IsIgnored()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1   \r\n", T0.AddMinutes(5))];
        var result = await _service.RunAsync(Target);

        Assert.Empty(result.Changes);
        Assert.Single(_git.Commits);
    }

    [Fact]
    public async Task Drop_DeletesTheFile_AndCommits()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        _catalog.Objects = [];
        var result = await _service.RunAsync(Target);

        Assert.Equal(ChangeKind.Dropped, Assert.Single(result.Changes).Kind);
        Assert.False(_vault.FileExists(ProcAPath));
        Assert.StartsWith("DROP [dbo].[usp_A]", _git.Commits[1].Message);
    }

    [Fact]
    public async Task Rename_MovesTheFile()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        _catalog.Objects = [Proc(1, "usp_B", "SELECT 1")];
        await _service.RunAsync(Target);

        Assert.False(_vault.FileExists(ProcAPath));
        Assert.True(_vault.FileExists("localhost/ProcVaultDemo/dbo/Procedures/usp_B.sql"));
        Assert.StartsWith("RENAME [dbo].[usp_A] -> [dbo].[usp_B]", _git.Commits[1].Message);
    }

    [Fact]
    public async Task RenamedAway_AndOldNameReused_KeepsBothFiles()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        // usp_A renamed to usp_B, then a brand-new usp_A created.
        _catalog.Objects = [Proc(1, "usp_B", "SELECT 1", T0.AddMinutes(1)), Proc(2, "usp_A", "SELECT 99", T0.AddMinutes(2))];
        await _service.RunAsync(Target);

        Assert.Equal("SELECT 99\n", _vault.ReadFile(ProcAPath));
        Assert.True(_vault.FileExists("localhost/ProcVaultDemo/dbo/Procedures/usp_B.sql"));
    }

    [Fact]
    public async Task Recreate_KeepsTheFile_AndFlagsPermissions()
    {
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await _service.RunAsync(Target);

        _catalog.Objects = [Proc(2, "usp_A", "SELECT 1")];
        var result = await _service.RunAsync(Target);

        Assert.Equal(ChangeKind.Recreated, Assert.Single(result.Changes).Kind);
        Assert.True(_vault.FileExists(ProcAPath));
        Assert.Contains("check permissions", _git.Commits[1].Message);
    }

    [Fact]
    public async Task ChangeThatGitFindsNothingToCommit_IsNotReported()
    {
        var git = new DiskVersionControl(_vaultPath);
        var service = new SnapshotService(_catalog, _vault, git,
            new FixedTimeProvider(new DateTimeOffset(T0.AddHours(1))), NullLogger<SnapshotService>.Instance);
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 1")];
        await service.RunAsync(Target);

        // Event mode already wrote the new text to the file before the snapshot runs.
        _vault.WriteFile(ProcAPath, "SELECT 2\n");
        git.CommitAll(new VaultCommit("ALTER by event", "dev1", "x", T0));
        _catalog.Objects = [Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(5))];

        var result = await service.RunAsync(Target);

        Assert.Empty(result.Changes);
        Assert.Equal(0, result.CommitCount);
    }
}
