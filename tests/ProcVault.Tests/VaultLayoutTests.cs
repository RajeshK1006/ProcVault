using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public class VaultLayoutTests
{
    [Theory]
    [InlineData("usp_GetOrders", "usp_GetOrders")]
    [InlineData("usp_Report/Monthly Summary", "usp_Report_Monthly Summary")]
    [InlineData(@"localhost\SQLEXPRESS", "localhost_SQLEXPRESS")]
    [InlineData("a:b*c?d\"e<f>g|h", "a_b_c_d_e_f_g_h")]
    [InlineData("trailing. ", "trailing")]
    [InlineData("..", "_")]
    [InlineData("CON", "_CON")]
    [InlineData("con.backup", "_con.backup")]
    [InlineData("CONSOLE", "CONSOLE")]
    public void Sanitize_ProducesSafeFileNames(string input, string expected)
    {
        Assert.Equal(expected, VaultLayout.Sanitize(input));
    }

    [Fact]
    public void AssignPaths_UsesServerDatabaseSchemaAndTypeFolders()
    {
        var view = new DbObject(2, "sales", "vw_Daily", ObjectTypes.View, T0, T0, "CREATE VIEW ...");
        var paths = VaultLayout.AssignPaths(Target, [Proc(1, "usp_A", "x"), view]);

        Assert.Equal("localhost/ProcVaultDemo/dbo/Procedures/usp_A.sql", paths[1]);
        Assert.Equal("localhost/ProcVaultDemo/sales/Views/vw_Daily.sql", paths[2]);
    }

    [Fact]
    public void AssignPaths_NamesThatCollideIgnoringCase_GetTheirObjectIdAppended()
    {
        var paths = VaultLayout.AssignPaths(Target, [Proc(10, "usp_x", "a"), Proc(11, "USP_X", "b"), Proc(12, "usp_y", "c")]);

        Assert.EndsWith("usp_x~10.sql", paths[10]);
        Assert.EndsWith("USP_X~11.sql", paths[11]);
        Assert.EndsWith("usp_y.sql", paths[12]);
    }

    [Fact]
    public void AssignPaths_NamesThatCollideAfterSanitizing_AreKeptApart()
    {
        var paths = VaultLayout.AssignPaths(Target, [Proc(1, "a/b", "x"), Proc(2, "a_b", "y")]);

        Assert.NotEqual(paths[1], paths[2]);
    }

    [Fact]
    public void Render_EncryptedObject_WritesAnExplanationInsteadOfCode()
    {
        var content = VaultLayout.Render(Proc(1, "usp_Secret", null));

        Assert.StartsWith("-- [dbo].[usp_Secret] is encrypted", content);
    }

    [Fact]
    public void Render_NormalizesAndEndsWithNewline()
    {
        Assert.Equal("CREATE PROC x\nAS SELECT 1;\n", VaultLayout.Render(Proc(1, "x", "CREATE PROC x  \r\nAS SELECT 1;\r\n\r\n")));
    }
}