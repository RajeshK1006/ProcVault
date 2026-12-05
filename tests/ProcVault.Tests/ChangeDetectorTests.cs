using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public class ChangeDetectorTests
{
    private static TrackedObject Tracked(DbObject o) =>
        new(o.ObjectId, o.FullName, o.TypeCode, DefinitionHasher.Hash(o), o.ModifiedUtc,
            VaultLayout.AssignPaths(Target, [o])[o.ObjectId]);

    private static ChangeSet Detect(IReadOnlyList<DbObject> now, params DbObject[] before) =>
        ChangeDetector.Detect(now, VaultLayout.AssignPaths(Target, now), before.Select(Tracked).ToList());

    [Fact]
    public void NothingChanged_ReportsNoChanges()
    {
        var a = Proc(1, "usp_A", "SELECT 1");

        var result = Detect([a], a);

        Assert.False(result.HasChanges);
        Assert.Equal(1, result.UnchangedCount);
    }

    [Fact]
    public void NewObject_IsAdded()
    {
        var result = Detect([Proc(1, "usp_A", "SELECT 1")]);

        Assert.Equal(ChangeKind.Added, Assert.Single(result.Changes).Kind);
    }

    [Fact]
    public void ChangedDefinition_IsModified()
    {
        var before = Proc(1, "usp_A", "SELECT 1");
        var after = Proc(1, "usp_A", "SELECT 2", T0.AddMinutes(1));

        Assert.Equal(ChangeKind.Modified, Assert.Single(Detect([after], before).Changes).Kind);
    }

    [Fact]
    public void AlterWithSameText_NewModifyDate_IsNotAChange()
    {
        var before = Proc(1, "usp_A", "SELECT 1");
        var after = Proc(1, "usp_A", "SELECT 1\r\n", T0.AddMinutes(1));

        Assert.False(Detect([after], before).HasChanges);
    }

    [Fact]
    public void MissingObject_IsDropped()
    {
        var change = Assert.Single(Detect([], Proc(1, "usp_A", "SELECT 1")).Changes);

        Assert.Equal(ChangeKind.Dropped, change.Kind);
        Assert.Equal("[dbo].[usp_A]", change.FullName);
    }

    [Fact]
    public void SameObjectIdNewName_IsRenamed_WithOldPath()
    {
        var before = Proc(1, "usp_Old", "SELECT 1");
        var after = Proc(1, "usp_New", "SELECT 1");

        var change = Assert.Single(Detect([after], before).Changes);

        Assert.Equal(ChangeKind.Renamed, change.Kind);
        Assert.EndsWith("usp_Old.sql", change.OldPath);
        Assert.EndsWith("usp_New.sql", change.Path);
    }

    [Fact]
    public void SameNameNewObjectId_IsRecreated_NotDropPlusAdd()
    {
        var before = Proc(1, "usp_A", "SELECT 1");
        var after = Proc(2, "usp_A", "SELECT 1");

        var change = Assert.Single(Detect([after], before).Changes);

        Assert.Equal(ChangeKind.Recreated, change.Kind);
        Assert.Null(change.OldPath);
    }

    [Fact]
    public void Changes_AreOrdered_DropsFirst_ThenByModifyTime()
    {
        var gone = Proc(9, "usp_Gone", "x");
        var late = Proc(2, "usp_Late", "x", T0.AddMinutes(10));
        var early = Proc(1, "usp_Early", "x", T0.AddMinutes(1));

        var order = Detect([late, early], gone).Changes.Select(c => c.FullName).ToArray();

        Assert.Equal(new[] { "[dbo].[usp_Gone]", "[dbo].[usp_Early]", "[dbo].[usp_Late]" }, order);
    }
}