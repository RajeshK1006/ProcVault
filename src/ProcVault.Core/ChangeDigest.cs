using System.Text;

namespace ProcVault.Core;

/// <summary>
/// Turns one run's changes into one email (edge case 3: one digest per database per cycle,
/// not one email per change), plus the audit-health alerts used by event mode.
/// Pure logic, so it's fully unit-tested.
/// </summary>
public static class ChangeDigest
{
    /// <summary>Snapshot mode. Returns null when there's nothing to report: a baseline, or no changes.</summary>
    public static EmailMessage? Build(SnapshotResult result, string databaseName, bool isProduction) =>
        result.IsBaseline
            ? null
            : Build(result.Target, result.Changes.Select(ReportedChange.From).ToList(), databaseName, isProduction);

    /// <summary>Any mode. Returns null when there are no changes.</summary>
    public static EmailMessage? Build(DatabaseTarget target, IReadOnlyList<ReportedChange> changes, string databaseName, bool isProduction)
    {
        if (changes.Count == 0)
        {
            return null;
        }

        var count = changes.Count;
        var noun = count == 1 ? "change" : "changes";
        var subject = $"[ProcVault] {Prefix(isProduction)}{databaseName}: {count} {noun}";

        var body = new StringBuilder();
        body.AppendLine($"{count} {noun} detected in {target.Label}{(isProduction ? " (PRODUCTION)" : "")}.");
        body.AppendLine();

        foreach (var change in changes)
        {
            var by = change.ChangedBy is null ? "" : $" by {change.ChangedBy}";
            body.AppendLine($"  {Verb(change.Kind),-9} {Describe(change)}{by}  {When(change)}");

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

    /// <summary>Sent when the audit trigger or table stops working, so auditing can't be switched off silently.</summary>
    public static EmailMessage AuditProblem(DatabaseTarget target, string databaseName, bool isProduction, AuditHealth health)
    {
        var problem = health switch
        {
            AuditHealth.TableMissing => $"the audit table {EventModeSchema.AuditTable} is missing",
            AuditHealth.TriggerMissing => $"the audit trigger {EventModeSchema.TriggerName} is missing",
            AuditHealth.TriggerDisabled => $"the audit trigger {EventModeSchema.TriggerName} is disabled",
            _ => "the audit is not working",
        };

        var body = new StringBuilder();
        body.AppendLine($"Event mode on {target.Label}{(isProduction ? " (PRODUCTION)" : "")}: {problem}.");
        body.AppendLine();
        body.AppendLine("Until it's fixed, ProcVault falls back to snapshot mode: changes are still versioned,");
        body.AppendLine("but without who made them, and changes between two runs can be missed.");
        body.AppendLine();
        body.AppendLine(health == AuditHealth.TriggerDisabled
            ? $"To restore it, run on this database: ENABLE TRIGGER {EventModeSchema.TriggerName} ON DATABASE;"
            : "To restore it, run db/03_event_mode.sql on this database.");

        return new EmailMessage($"[ProcVault] {Prefix(isProduction)}{databaseName}: audit {Short(health)}", body.ToString());
    }

    /// <summary>Sent once the audit works again after a problem.</summary>
    public static EmailMessage AuditRestored(DatabaseTarget target, string databaseName, bool isProduction) =>
        new($"[ProcVault] {Prefix(isProduction)}{databaseName}: audit restored",
            $"Event mode on {target.Label} is working again. Every change is recorded with who made it.\n");

    private static string Prefix(bool isProduction) => isProduction ? "PROD " : "";

    private static string Short(AuditHealth health) => health switch
    {
        AuditHealth.TableMissing => "table missing",
        AuditHealth.TriggerMissing => "trigger missing",
        AuditHealth.TriggerDisabled => "trigger disabled",
        _ => "not working",
    };

    private static string Verb(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "CREATE",
        ChangeKind.Modified => "ALTER",
        ChangeKind.Dropped => "DROP",
        ChangeKind.Renamed => "RENAME",
        ChangeKind.Recreated => "RECREATE",
        _ => kind.ToString().ToUpperInvariant(),
    };

    private static string Describe(ReportedChange change) => change.Kind == ChangeKind.Renamed && change.PreviousFullName is not null
        ? $"{change.PreviousFullName} -> {change.FullName}"
        : change.FullName;

    private static string When(ReportedChange change) => change.ChangedAtUtc is null
        ? "(time unknown: dropped)"
        : $"({change.ChangedAtUtc.Value:yyyy-MM-dd HH:mm} UTC)";
}