using System.Text.RegularExpressions;

namespace ProcVault.Core;

public sealed record ParsedCommitMessage(
    ChangeKind? Kind,
    ChangeSource Source,
    long? AuditEventId,
    string? Host,
    string? Program);

/// <summary>
/// Reads back the commit messages ProcVault writes (see SnapshotService and EventModeService),
/// so the UI can show change type, source, machine and tool without storing anything extra.
/// </summary>
public static partial class CommitMessageParser
{
    public static ParsedCommitMessage Parse(string message)
    {
        var subject = message.Split('\n', 2)[0].Trim();

        if (subject.StartsWith("Baseline ", StringComparison.Ordinal))
        {
            return new ParsedCommitMessage(null, ChangeSource.Baseline, null, null, null);
        }

        var kind = subject.Split(' ', 2)[0] switch
        {
            "CREATE" => ChangeKind.Added,
            "ALTER" => ChangeKind.Modified,
            "DROP" => ChangeKind.Dropped,
            "RENAME" => ChangeKind.Renamed,
            "RECREATE" => ChangeKind.Recreated,
            _ => (ChangeKind?)null,
        };

        var source = message.Contains("Detected by ProcVault event mode.", StringComparison.Ordinal) ? ChangeSource.Event
            : message.Contains("Detected by ProcVault snapshot mode.", StringComparison.Ordinal) ? ChangeSource.Snapshot
            : ChangeSource.Unknown;

        var auditMatch = AuditEventLine().Match(message);
        long? auditEventId = auditMatch.Success ? long.Parse(auditMatch.Groups["id"].Value) : null;

        var changedBy = ChangedByLine().Match(message);
        var host = changedBy.Success && changedBy.Groups["host"].Success ? changedBy.Groups["host"].Value : null;
        var program = changedBy.Success && changedBy.Groups["program"].Success ? changedBy.Groups["program"].Value : null;

        return new ParsedCommitMessage(kind, source, auditEventId, host, program);
    }

    [GeneratedRegex(@"^Audit event: (?<id>\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex AuditEventLine();

    // "Changed by: LOGIN on HOST (PROGRAM)" — host and program are optional.
    [GeneratedRegex(@"^Changed by: (?<login>.+?)(?: on (?<host>[^()\r\n]+?))?(?: \((?<program>[^\r\n]+)\))?\s*$", RegexOptions.Multiline)]
    private static partial Regex ChangedByLine();
}