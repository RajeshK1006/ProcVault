using ProcVault.Core;
using static ProcVault.Tests.TestData;

namespace ProcVault.Tests;

public class DefinitionHasherTests
{
    [Fact]
    public void LineEndingsAndTrailingSpaces_DoNotChangeTheHash()
    {
        var windows = Proc(1, "usp_X", "CREATE PROC usp_X\r\nAS\r\nSELECT 1;\r\n");
        var unix = Proc(1, "usp_X", "CREATE PROC usp_X   \nAS\nSELECT 1;\n\n");

        Assert.Equal(DefinitionHasher.Hash(windows), DefinitionHasher.Hash(unix));
    }

    [Fact]
    public void RealCodeChange_ChangesTheHash()
    {
        var before = Proc(1, "usp_X", "CREATE PROC usp_X AS SELECT 1;");
        var after = Proc(1, "usp_X", "CREATE PROC usp_X AS SELECT 2;");

        Assert.NotEqual(DefinitionHasher.Hash(before), DefinitionHasher.Hash(after));
    }

    [Fact]
    public void IndentationChange_IsTreatedAsAChange()
    {
        var before = Proc(1, "usp_X", "AS\nSELECT 1;");
        var after = Proc(1, "usp_X", "AS\n    SELECT 1;");

        Assert.NotEqual(DefinitionHasher.Hash(before), DefinitionHasher.Hash(after));
    }

    [Fact]
    public void EncryptedObject_HashFollowsModifyDate()
    {
        var first = Proc(1, "usp_Secret", null, T0);
        var same = Proc(1, "usp_Secret", null, T0);
        var later = Proc(1, "usp_Secret", null, T0.AddMinutes(5));

        Assert.Equal(DefinitionHasher.Hash(first), DefinitionHasher.Hash(same));
        Assert.NotEqual(DefinitionHasher.Hash(first), DefinitionHasher.Hash(later));
    }

    [Fact]
    public void Normalize_ProducesLfAndTrimsBlankEdges()
    {
        Assert.Equal("A\nB", DefinitionHasher.Normalize("\r\n  \r\nA  \r\nB\r\n\r\n"));
    }
}