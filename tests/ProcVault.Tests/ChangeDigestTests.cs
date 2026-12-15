using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public class ChangeDigestTests
{
    private static SnapshotResult Result(bool baseline, params ObjectChange[] changes) =>
        new(Target, baseline, ObjectCount: 16, changes, CommitCount: changes.Length, PreviousRunUtc: T0);

    private static ObjectChange Altered(string name, string definition = "SELECT secret_column FROM dbo.Pricing") =>
        new(ChangeKind.Modified, $"x/{name}.sql", Proc(1, name, definition, T0.AddMinutes(31)), null);

    [Fact]
    public void Baseline_ProducesNoEmail()
    {
        Assert.Null(ChangeDigest.Build(Result(baseline: true), "Demo", isProduction: false));
    }

    [Fact]
    public void NoChanges_ProducesNoEmail()
    {
        Assert.Null(ChangeDigest.Build(Result(baseline: false), "Demo", isProduction: false));
    }

    [Fact]
    public void Subject_CountsChanges()
    {
        var message = ChangeDigest.Build(Result(false, Altered("usp_A"), Altered("usp_B")), "Demo", false)!;

        Assert.Equal("[ProcVault] Demo: 2 changes", message.Subject);
    }

    [Fact]
    public void SingleChange_UsesSingularNoun()
    {
        var message = ChangeDigest.Build(Result(false, Altered("usp_A")), "Demo", false)!;

        Assert.Equal("[ProcVault] Demo: 1 change", message.Subject);
    }

    [Fact]
    public void Production_IsFlaggedInSubjectAndBody()
    {
        var message = ChangeDigest.Build(Result(false, Altered("usp_A")), "Plant", isProduction: true)!;

        Assert.StartsWith("[ProcVault] PROD Plant", message.Subject);
        Assert.Contains("(PRODUCTION)", message.Body);
    }

    [Fact]
    public void Body_ListsVerbNameAndTime()
    {
        var message = ChangeDigest.Build(Result(false, Altered("usp_A")), "Demo", false)!;

        Assert.Contains("ALTER", message.Body);
        Assert.Contains("[dbo].[usp_A]", message.Body);
        Assert.Contains("2026-11-29 08:31 UTC", message.Body);
    }

    [Fact]
    public void Body_NeverContainsSqlText()
    {
        var message = ChangeDigest.Build(Result(false, Altered("usp_A", "SELECT secret_column FROM dbo.Pricing")), "Demo", false)!;

        Assert.DoesNotContain("secret_column", message.Body);
    }

    [Fact]
    public void Recreated_WarnsAboutPermissions()
    {
        var previous = new TrackedObject(1, "[dbo].[usp_A]", ObjectTypes.Procedure, "h", T0, "x/usp_A.sql");
        var recreated = new ObjectChange(ChangeKind.Recreated, "x/usp_A.sql", Proc(2, "usp_A", "x"), previous);

        var message = ChangeDigest.Build(Result(false, recreated), "Demo", false)!;

        Assert.Contains("RECREATE", message.Body);
        Assert.Contains("GRANT permissions may have been lost", message.Body);
    }

    [Fact]
    public void Renamed_ShowsOldAndNewName()
    {
        var previous = new TrackedObject(1, "[dbo].[usp_Old]", ObjectTypes.Procedure, "h", T0, "x/usp_Old.sql");
        var renamed = new ObjectChange(ChangeKind.Renamed, "x/usp_New.sql", Proc(1, "usp_New", "x"), previous, "x/usp_Old.sql");

        var message = ChangeDigest.Build(Result(false, renamed), "Demo", false)!;

        Assert.Contains("[dbo].[usp_Old] -> [dbo].[usp_New]", message.Body);
    }

    [Fact]
    public void Dropped_SaysTimeIsUnknown()
    {
        var previous = new TrackedObject(1, "[dbo].[usp_Gone]", ObjectTypes.Procedure, "h", T0, "x/usp_Gone.sql");
        var dropped = new ObjectChange(ChangeKind.Dropped, "x/usp_Gone.sql", null, previous);

        var message = ChangeDigest.Build(Result(false, dropped), "Demo", false)!;

        Assert.Contains("DROP", message.Body);
        Assert.Contains("time unknown", message.Body);
    }
}
