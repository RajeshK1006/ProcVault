using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

/// <summary>
/// One database the worker watches, with its own SnapshotService (its own connection).
/// <paramref name="Events"/> is set when the database runs in event mode.
/// </summary>
public sealed record MonitoredDatabase(
    string Name,
    bool IsProduction,
    DatabaseTarget Target,
    SnapshotService Snapshot,
    EventModeService? Events = null);

public sealed record CycleSummary(int Succeeded, int Failed, int EmailsSent);

/// <summary>
/// One pass over every monitored database: run it (snapshot or event mode), then email a digest if anything
/// changed. A failure in one database (server down, timeout) is logged and the cycle moves on to the next.
/// </summary>
public sealed class SnapshotCycle(
    IReadOnlyList<MonitoredDatabase> databases,
    INotifier notifier,
    TimeProvider clock,
    TimeSpan interval,
    ILogger<SnapshotCycle> logger)
{
    // Last audit health seen per database, so a broken trigger is emailed once, not every cycle.
    // In memory on purpose: after a restart, a still-broken trigger is reported once more.
    private readonly Dictionary<string, AuditHealth> _lastHealth = new(StringComparer.OrdinalIgnoreCase);

    public async Task<CycleSummary> RunAsync(CancellationToken ct = default)
    {
        int succeeded = 0, failed = 0, emailsSent = 0;

        foreach (var db in databases)
        {
            ct.ThrowIfCancellationRequested();

            List<EmailMessage> messages;
            try
            {
                messages = db.Events is null
                    ? await RunSnapshotModeAsync(db, ct)
                    : await RunEventModeAsync(db, ct);
                succeeded++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // shutting down: stop cleanly, don't log as a failure
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogError(ex, "Run failed for {Database} ({Target}); continuing with the next database",
                    db.Name, db.Target.Label);
                continue;
            }

            foreach (var message in messages)
            {
                if (await TrySendAsync(db, message, ct))
                {
                    emailsSent++;
                }
            }
        }

        return new CycleSummary(succeeded, failed, emailsSent);
    }

    private async Task<List<EmailMessage>> RunSnapshotModeAsync(MonitoredDatabase db, CancellationToken ct)
    {
        var result = await db.Snapshot.RunAsync(db.Target, ct);
        WarnIfCatchingUp(db, result);

        var digest = ChangeDigest.Build(result, db.Name, db.IsProduction);
        return digest is null ? [] : [digest];
    }

    private async Task<List<EmailMessage>> RunEventModeAsync(MonitoredDatabase db, CancellationToken ct)
    {
        var result = await db.Events!.RunAsync(db.Target, ct);
        var messages = new List<EmailMessage>();

        var hadHealth = _lastHealth.TryGetValue(db.Name, out var previous);
        _lastHealth[db.Name] = result.Health;

        if (result.Health != AuditHealth.Ok && (!hadHealth || previous != result.Health))
        {
            messages.Add(ChangeDigest.AuditProblem(db.Target, db.Name, db.IsProduction, result.Health));
        }
        else if (result.Health == AuditHealth.Ok && hadHealth && previous != AuditHealth.Ok)
        {
            messages.Add(ChangeDigest.AuditRestored(db.Target, db.Name, db.IsProduction));
        }

        var digest = ChangeDigest.Build(db.Target, result.AllChanges, db.Name, db.IsProduction);
        if (digest is not null)
        {
            messages.Add(digest);
        }

        return messages;
    }

    private async Task<bool> TrySendAsync(MonitoredDatabase db, EmailMessage message, CancellationToken ct)
    {
        try
        {
            await notifier.SendAsync(message, ct);
            logger.LogInformation("Email sent for {Database}: {Subject}", db.Name, message.Subject);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The changes are already committed to the vault; only the alert is lost.
            logger.LogError(ex, "Could not send email for {Database} ({Subject}). Changes are committed; email skipped",
                db.Name, message.Subject);
            return false;
        }
    }

    /// <summary>
    /// Edge case 5 (snapshot mode only): if the worker was down, the first run catches up. Say so, because
    /// versions in between were never captured. Event mode doesn't need this: the audit table kept every event.
    /// </summary>
    private void WarnIfCatchingUp(MonitoredDatabase db, SnapshotResult result)
    {
        if (result.PreviousRunUtc is not { } previousRun)
        {
            return;
        }

        var gap = clock.GetUtcNow().UtcDateTime - previousRun;
        if (gap > interval * 3)
        {
            logger.LogWarning(
                "{Database}: catching up after {Minutes:N0} minutes without a run (last run {LastRun:u}). " +
                "{Changes} change(s) committed now; versions in between were not captured",
                db.Name, gap.TotalMinutes, previousRun, result.Changes.Count);
        }
    }
}