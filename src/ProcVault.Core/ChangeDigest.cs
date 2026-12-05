using System.Text;

namespace ProcVault.Core;

/// <summary>
/// Turns one snapshot result into one email (edge case 3: one digest per database per cycle,
/// not one email per change). Pure logic, so it's fully unit-tested.
/// </summary>
public static class ChangeDigest
{
    /// <summary>Returns null when there's nothing to report: a baseline, or no changes.</summary>
    public static EmailMessage? Build(SnapshotResult result, string databaseName, bool isProduction)
    {
        if (result.IsBaseline || result.Changes.Count == 0)
        {
            return null;
        }

        var count = result.Changes.Count;
        var noun = count == 1 ? "change" : "changes";
        var subject = $"[ProcVault] {(isProduction ? "PROD " : "")}{databaseName}: {count} {noun}";

        var body = new StringBuilder();
        body.AppendLine($"{count} {noun} detected in {result.Target.Label}{(isProduction ? " (PRODUCTION)" : "")}.");
        body.AppendLine();

        foreach (var change in result.Changes)
        {
            body.AppendLine($"  {Verb(change.Kind),-9} {Describe(change)}  {When(change)}");

            if (change.Kind == ChangeKind.Recreated)
            {
                body.AppendLine("            Dropped and created again: GRANT permissions may have been lost. Check them.");
            }
        }

        // Edge case 11: names and times only. SQL text never goes into email.
        body.AppendLine();
        body.AppendLine("SQL definitions are not included in this email. Review the diffs in the ProcVault vault.");

        return new EmailMessage(subject, body.ToString());
    }

    private static string Verb(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "CREATE",
        ChangeKind.Modified => "ALTER",
        ChangeKind.Dropped => "DROP",
        ChangeKind.Renamed => "RENAME",
        ChangeKind.Recreated => "RECREATE",
        _ => kind.ToString().ToUpperInvariant(),
    };

    private static string Describe(ObjectChange change) => change.Kind == ChangeKind.Renamed
        ? $"{change.Previous!.FullName} -> {change.FullName}"
        : change.FullName;

    private static string When(ObjectChange change) => change.Current is null
        ? "(time unknown: dropped)"
        : $"({change.Current.ModifiedUtc:yyyy-MM-dd HH:mm} UTC)";
}