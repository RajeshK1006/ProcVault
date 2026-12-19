using ProcVault.Core;

namespace ProcVault.Tests;

public class SqlModuleTextTests
{
    [Theory]
    [InlineData("ALTER PROCEDURE dbo.x AS SELECT 1", "CREATE PROCEDURE dbo.x AS SELECT 1")]
    [InlineData("alter procedure dbo.x AS SELECT 1", "CREATE procedure dbo.x AS SELECT 1")]
    [InlineData("CREATE OR ALTER PROCEDURE dbo.x AS SELECT 1", "CREATE PROCEDURE dbo.x AS SELECT 1")]
    [InlineData("create or alter view dbo.v AS SELECT 1", "create view dbo.v AS SELECT 1")]
    [InlineData("CREATE PROCEDURE dbo.x AS SELECT 1", "CREATE PROCEDURE dbo.x AS SELECT 1")]
    [InlineData("-- header\n/* note */\nALTER PROCEDURE dbo.x AS SELECT 1", "-- header\n/* note */\nCREATE PROCEDURE dbo.x AS SELECT 1")]
    public void AsStored_MatchesWhatSqlServerKeeps(string typed, string stored)
    {
        Assert.Equal(stored, SqlModuleText.AsStored(typed));
    }

    [Fact]
    public void AsStored_OnlyTouchesTheFirstKeyword()
    {
        const string text = "CREATE PROCEDURE dbo.x AS ALTER TABLE t ADD c int";

        Assert.Equal(text, SqlModuleText.AsStored(text));
    }

    [Fact]
    public void AsStored_DoesNotMatchAlterInsideAWord()
    {
        const string text = "ALTERNATIVE text";

        Assert.Equal(text, SqlModuleText.AsStored(text));
    }
}