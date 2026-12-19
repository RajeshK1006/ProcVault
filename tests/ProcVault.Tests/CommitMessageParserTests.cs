using ProcVault.Core;

namespace ProcVault.Tests;

public class CommitMessageParserTests
{
    private const string EventCommit = """
        ALTER [dbo].[prc_Test]

        Database: localhost/ProcVaultDemo
        Type: Procedure
        Changed by: LAPTOP-7MN867P0\Rajesh on LAPTOP-7MN867P0 (Microsoft SQL Server Management Studio - Query)
        Time (UTC): 2026-12-19 08:25:45
        Audit event: 6
        Detected by ProcVault event mode.
        """;

    private const string SnapshotCommit = """
        RECREATE [dbo].[usp_A] (dropped and created again: check permissions)

        Database: localhost/ProcVaultDemo
        Type: Procedure
        Object ID: 1234
        Modified (UTC): 2026-12-19 08:00:00
        Detected by ProcVault snapshot mode.
        """;

    [Fact]
    public void EventCommit_GivesKindSourceAuditIdHostAndProgram()
    {
        var parsed = CommitMessageParser.Parse(EventCommit);

        Assert.Equal(ChangeKind.Modified, parsed.Kind);
        Assert.Equal(ChangeSource.Event, parsed.Source);
        Assert.Equal(6, parsed.AuditEventId);
        Assert.Equal("LAPTOP-7MN867P0", parsed.Host);
        Assert.Equal("Microsoft SQL Server Management Studio - Query", parsed.Program);
    }

    [Fact]
    public void SnapshotCommit_HasNoWhoDetails()
    {
        var parsed = CommitMessageParser.Parse(SnapshotCommit);

        Assert.Equal(ChangeKind.Recreated, parsed.Kind);
        Assert.Equal(ChangeSource.Snapshot, parsed.Source);
        Assert.Null(parsed.AuditEventId);
        Assert.Null(parsed.Host);
        Assert.Null(parsed.Program);
    }

    [Fact]
    public void Baseline_IsRecognised()
    {
        var parsed = CommitMessageParser.Parse("Baseline localhost/ProcVaultDemo: 16 objects");

        Assert.Equal(ChangeSource.Baseline, parsed.Source);
        Assert.Null(parsed.Kind);
    }

    [Theory]
    [InlineData("CREATE [dbo].[x]", ChangeKind.Added)]
    [InlineData("DROP [dbo].[x]", ChangeKind.Dropped)]
    [InlineData("RENAME [dbo].[a] -> [dbo].[b]", ChangeKind.Renamed)]
    public void Subject_VerbGivesKind(string subject, ChangeKind expected)
    {
        Assert.Equal(expected, CommitMessageParser.Parse(subject).Kind);
    }

    [Fact]
    public void ChangedByWithoutHostOrProgram_StillParses()
    {
        var parsed = CommitMessageParser.Parse("ALTER [dbo].[x]\n\nChanged by: sa\nDetected by ProcVault event mode.");

        Assert.Equal(ChangeSource.Event, parsed.Source);
        Assert.Null(parsed.Host);
        Assert.Null(parsed.Program);
    }

    [Fact]
    public void ForeignCommit_IsUnknownNotAnError()
    {
        var parsed = CommitMessageParser.Parse("Manual fix by a human");

        Assert.Null(parsed.Kind);
        Assert.Equal(ChangeSource.Unknown, parsed.Source);
    }
}