using ProcVault.Core;

namespace ProcVault.Tests;

public class DbObjectTests
{
    private static DbObject Make(string? definition, string type = ObjectTypes.Procedure) =>
        new(1, "dbo", "usp_GetOrders", type, DateTime.UtcNow, DateTime.UtcNow, definition);

    [Fact]
    public void FullName_IsBracketedSchemaAndName()
    {
        Assert.Equal("[dbo].[usp_GetOrders]", Make("CREATE PROC ...").FullName);
    }

    [Fact]
    public void NullDefinition_IsTreatedAsEncrypted()
    {
        Assert.True(Make(definition: null).IsEncrypted);
        Assert.False(Make("CREATE PROC ...").IsEncrypted);
    }

    [Theory]
    [InlineData(ObjectTypes.Procedure, "Procedure")]
    [InlineData(ObjectTypes.View, "View")]
    [InlineData(ObjectTypes.InlineTableFunction, "Inline table function")]
    [InlineData("XX", "XX")]
    public void TypeName_MapsKnownCodes_AndFallsBackToCode(string code, string expected)
    {
        Assert.Equal(expected, Make("x", code).TypeName);
    }
}
