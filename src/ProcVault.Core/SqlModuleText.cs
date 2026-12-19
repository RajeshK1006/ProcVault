using System.Text.RegularExpressions;

namespace ProcVault.Core;

/// <summary>
/// Converts the statement text recorded by the DDL trigger into the form SQL Server stores in sys.sql_modules.
/// </summary>
/// <remarks>
/// SQL Server rewrites the first keyword when it saves a definition:
/// <c>ALTER PROCEDURE</c> is stored as <c>CREATE PROCEDURE</c>, and <c>CREATE OR ALTER</c> loses its <c>OR ALTER</c>.
/// Without this, an event commit and the safety-net snapshot would differ by that one word,
/// and every ALTER would be committed twice. Comments before the keyword are kept, as SQL Server keeps them.
/// </remarks>
public static partial class SqlModuleText
{
    public static string AsStored(string commandText)
    {
        var alter = LeadingAlter().Match(commandText);
        if (alter.Success)
        {
            return string.Concat(alter.Groups["lead"].Value, "CREATE", commandText.AsSpan(alter.Length));
        }

        var createOrAlter = LeadingCreateOrAlter().Match(commandText);
        if (createOrAlter.Success)
        {
            return string.Concat(createOrAlter.Groups["lead"].Value, createOrAlter.Groups["create"].Value,
                commandText.AsSpan(createOrAlter.Length));
        }

        return commandText;
    }

    // Leading whitespace and comments (-- line and /* block */), then the keyword.
    private const string Lead = @"^(?<lead>(?:\s+|--[^\n]*(?:\n|$)|/\*.*?\*/)*)";

    [GeneratedRegex(Lead + @"ALTER\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LeadingAlter();

    [GeneratedRegex(Lead + @"(?<create>CREATE)\s+OR\s+ALTER\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LeadingCreateOrAlter();
}