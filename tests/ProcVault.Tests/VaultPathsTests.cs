using ProcVault.Core;

namespace ProcVault.Tests;

public class VaultPathsTests
{
    [Fact]
    public void TryParse_ReadsServerDatabaseSchemaTypeAndName()
    {
        var obj = VaultPaths.TryParse("localhost/ProcVaultDemo/sales/Procedures/usp_GetDailySales.sql")!;

        Assert.Equal("localhost", obj.Server);
        Assert.Equal("ProcVaultDemo", obj.Database);
        Assert.Equal("sales", obj.Schema);
        Assert.Equal("Procedure", obj.TypeName);
        Assert.Equal("usp_GetDailySales", obj.Name);
    }

    [Fact]
    public void TryParse_RoundTripsWhatVaultLayoutWrites()
    {
        var view = new DbObject(2, "dbo", "vw_OrderSummary", ObjectTypes.View, TestData.T0, TestData.T0, "x");
        var path = VaultLayout.AssignPaths(TestData.Target, [view])[2];

        var obj = VaultPaths.TryParse(path)!;

        Assert.Equal("vw_OrderSummary", obj.Name);
        Assert.Equal("View", obj.TypeName);
    }

    [Theory]
    [InlineData("localhost/ProcVaultDemo/dbo/usp_A.sql")]            // too few segments
    [InlineData("localhost/ProcVaultDemo/dbo/Tables/Orders.sql")]    // unknown type folder
    [InlineData("localhost/ProcVaultDemo/dbo/Procedures/usp_A.txt")] // not .sql
    public void TryParse_RejectsPathsOutsideTheLayout(string path)
    {
        Assert.Null(VaultPaths.TryParse(path));
    }

    [Theory]
    [InlineData("../../Windows/win.ini")]
    [InlineData("localhost/../../secret.sql")]
    [InlineData("/etc/passwd.sql")]
    [InlineData(@"localhost\ProcVaultDemo\dbo\Procedures\x.sql")]
    [InlineData("localhost//dbo/Procedures/x.sql")]
    [InlineData("")]
    [InlineData((string?)null)]
    public void IsSafeObjectPath_RejectsTraversalAndOddInput(string? path)
    {
        Assert.False(VaultPaths.IsSafeObjectPath(path));
    }

    [Theory]
    [InlineData("6c330f2", true)]
    [InlineData("6c330f2516f5fbc5ba812eea268d6b23b7c8b3e3", true)]
    [InlineData("6c330f", false)]   // too short
    [InlineData("HEAD~1", false)]   // git syntax is not accepted, only ids
    [InlineData("zzzzzzz", false)]
    [InlineData(null, false)]
    public void IsValidSha_AcceptsOnlyCommitIds(string? sha, bool expected)
    {
        Assert.Equal(expected, VaultPaths.IsValidSha(sha));
    }
}