using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

public sealed record EventModeResult(
    SnapshotResult Snapshot,
    IReadOnlyList<ReportedChange> EventChanges,
    AuditHealth Health,
    int EventsProcessed)
{
    /// <summary>Everything worth emailing: event commits first, then anything the safety-net snapshot found.</summary>
    public IReadOnlyList<ReportedChange> AllChanges => Snapshot.IsBaseline
        ? EventChanges
        : [.. EventChanges, .. Snapshot.Changes.Select(ReportedChange.From)];
}

/// <summary>
/// Event mode for one database: turn every new audit row into a commit authored by the SQL login,
/// then run the normal snapshot as a safety net.
/// </summary>
/// <remarks>
/// Order of a run:
/// 1. Check the trigger and table are in place (a broken audit is reported, never fatal).
/// 2. First run: baseline from the catalog, and start reading events after the newest existing row,
///    because older rows are already part of that baseline.
/// 3. Later runs: apply each event after LastEventId as its own commit; save the new LastEventId.
/// 4. Run the snapshot: it catches changes the trigger couldn't see (made before it was installed,
///    or while it was disabled). Normally it finds nothing, because the events already wrote the same text.
/// </remarks>
public sealed class EventModeService(
    IDdlEventSource events,
    SnapshotService snapshot,
    VaultStore vault,
    IVersionControl versionControl,
    ILogger<EventModeService> logger)
{
    /// <summary>Events applied per run. A larger backlog continues on the next run.</summary>
    public const int BatchSize = 500;

    private const string AuthorEmail = "procvault@localhost";

    public async Task<EventModeResult> RunAsync(DatabaseTarget target, CancellationToken ct = default)
    {
        vault.EnsureInitialized();
        versionControl.EnsureRepository();

        var health = await events.CheckHealthAsync(ct);
        if (health != AuditHealth.Ok)
        {
            logger.LogWarning("{Target}: audit is not working ({Health}); falling back to snapshot only", target.Label, health);
        }

        var state = vault.LoadState(target);

        if (state is null)
        {
            // Read the bookmark BEFORE the baseline: an event arriving in between is replayed next run,
            // which is harmless (same text, nothing to commit). Reading it after could skip one.
            var startAfter = health == AuditHealth.TableMissing ? 0 : await events.GetLastIdAsync(ct);
            var baseline = await snapshot.RunAsync(target, ct);
            SaveLastEventId(target, startAfter);

            logger.LogInformation("{Target}: event mode starts after audit Id {Id}", target.Label, startAfter);
            return new EventModeResult(baseline, [], health, EventsProcessed: 0);
        }

        IReadOnlyList<ReportedChange> eventChanges = [];
        var processed = 0;
        if (health != AuditHealth.TableMissing)
        {
            (eventChanges, processed) = await ApplyEventsAsync(target, state.LastEventId, ct);
        }

        var safetyNet = await snapshot.RunAsync(target, ct);
        return new EventModeResult(safetyNet, eventChanges, health, processed);
    }

    private async Task<(IReadOnlyList<ReportedChange> Changes, int Processed)> ApplyEventsAsync(
        DatabaseTarget target, long lastEventId, CancellationToken ct)
    {
        var batch = await events.ReadAfterAsync(lastEventId, BatchSize, ct);
        if (batch.Count == 0)
        {
            return ([], 0);
        }

        var changes = new List<ReportedChange>();
        foreach (var e in batch)
        {
            ct.ThrowIfCancellationRequested();

            var change = Apply(target, e);
            if (change is not null && versionControl.CommitAll(BuildCommit(target, e, change)))
            {
                changes.Add(change);
                logger.LogInformation("{Kind} {Object} by {Login} in {Target} (audit Id {Id})",
                    change.Kind, change.FullName, e.LoginName, target.Label, e.Id);
            }

            lastEventId = e.Id;
        }

        // Saved once per batch. If the process dies mid-batch, the batch is replayed next run:
        // re-writing identical files gives git nothing to commit, so nothing is committed twice.
        SaveLastEventId(target, lastEventId);

        if (batch.Count == BatchSize)
        {
            logger.LogInformation("{Target}: more than {BatchSize} events waiting; continuing next run", target.Label, BatchSize);
        }

        return (changes, batch.Count);
    }

    /// <summary>Writes, deletes or moves the object's file for one event. Returns null for events ProcVault ignores.</summary>
    private ReportedChange? Apply(DatabaseTarget target, DdlEvent e)
    {
        var typeCode = VaultLayout.TypeCodeFor(e.ObjectType);
        if (typeCode is null || e.SchemaName is null || e.ObjectName is null)
        {
            return null;
        }

        var path = VaultLayout.PathFor(target, e.SchemaName, e.ObjectName, typeCode);
        var kind = KindOf(e.EventType);

        switch (kind)
        {
            case ChangeKind.Added:
            case ChangeKind.Modified:
                // The trigger stores NULL text for WITH ENCRYPTION objects.
                vault.WriteFile(path, e.CommandText is null
                    ? VaultLayout.RenderEncrypted(e.FullName, e.EventTimeUtc)
                    : VaultLayout.RenderDefinition(SqlModuleText.AsStored(e.CommandText)));
                return new ReportedChange(kind.Value, e.FullName, null, e.EventTimeUtc, e.LoginName);

            case ChangeKind.Dropped:
                vault.DeleteFile(path);
                return new ReportedChange(ChangeKind.Dropped, e.FullName, null, e.EventTimeUtc, e.LoginName);

            case ChangeKind.Renamed when e.NewObjectName is not null:
                var newPath = VaultLayout.PathFor(target, e.SchemaName, e.NewObjectName, typeCode);
                if (vault.FileExists(path))
                {
                    // Like SQL Server itself, the text keeps its old name inside; only the file moves.
                    var content = vault.ReadFile(path);
                    vault.DeleteFile(path);
                    vault.WriteFile(newPath, content);
                }

                return new ReportedChange(ChangeKind.Renamed, $"[{e.SchemaName}].[{e.NewObjectName}]", e.FullName, e.EventTimeUtc, e.LoginName);

            default:
                return null;
        }
    }

    private static ChangeKind? KindOf(string eventType) => eventType.ToUpperInvariant() switch
    {
        var t when t.StartsWith("CREATE_", StringComparison.Ordinal) => ChangeKind.Added,
        var t when t.StartsWith("ALTER_", StringComparison.Ordinal) => ChangeKind.Modified,
        var t when t.StartsWith("DROP_", StringComparison.Ordinal) => ChangeKind.Dropped,
        "RENAME" => ChangeKind.Renamed,
        _ => null,
    };

    private static VaultCommit BuildCommit(DatabaseTarget target, DdlEvent e, ReportedChange change)
    {
        var subject = change.Kind switch
        {
            ChangeKind.Added => $"CREATE {change.FullName}",
            ChangeKind.Modified => $"ALTER {change.FullName}",
            ChangeKind.Dropped => $"DROP {change.FullName}",
            ChangeKind.Renamed => $"RENAME {change.PreviousFullName} -> {change.FullName}",
            _ => change.FullName,
        };

        var body = $"""
            Database: {target.Label}
            Type: {ObjectTypes.ToName(VaultLayout.TypeCodeFor(e.ObjectType) ?? "")}
            Changed by: {e.LoginName}{(e.HostName is null ? "" : $" on {e.HostName}")}{(e.ProgramName is null ? "" : $" ({e.ProgramName})")}
            Time (UTC): {e.EventTimeUtc:yyyy-MM-dd HH:mm:ss}
            Audit event: {e.Id}
            Detected by ProcVault event mode.
            """;

        // The SQL login becomes the git author, so `git log` and `git blame` show who changed what.
        return new VaultCommit($"{subject}\n\n{body}", e.LoginName, AuthorEmail, new DateTimeOffset(e.EventTimeUtc, TimeSpan.Zero));
    }

    private void SaveLastEventId(DatabaseTarget target, long lastEventId)
    {
        var state = vault.LoadState(target);
        if (state is not null)
        {
            vault.SaveState(target, state with { LastEventId = lastEventId });
        }
    }
}