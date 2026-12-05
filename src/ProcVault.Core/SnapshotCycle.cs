using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

/// <summary>One database the worker watches, with its own SnapshotService (its own connection).</summary>
public sealed record MonitoredDatabase(string Name, bool IsProduction, DatabaseTarget Target, SnapshotService Snapshot);

public sealed record CycleSummary(int Succeeded, int Failed, int EmailsSent);

/// <summary>
/// One pass over every monitored database: snapshot it, then email a digest if anything changed.
/// A failure in one database (server down, timeout) is logged and the cycle moves on to the next.
/// </summary>
public sealed class SnapshotCycle(
    IReadOnlyList<MonitoredDatabase> databases,
    INotifier notifier,
    TimeProvider clock,
    TimeSpan interval,
    ILogger<SnapshotCycle> logger)
{
    public async Task<CycleSummary> RunAsync(CancellationToken ct = default)
    {
        int succeeded = 0, failed = 0, emailsSent = 0;

        foreach (var db in databases)
        {
            ct.ThrowIfCancellationRequested();

            SnapshotResult result;
            try
            {
                result = await db.Snapshot.RunAsync(db.Target, ct);
                succeeded++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // shutting down: stop cleanly, don't log as a failure
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogError(ex, "Snapshot failed for {Database} ({Target}); continuing with the next database",
                    db.Name, db.Target.Label);
                continue;
            }

            WarnIfCatchingUp(db, result);

            var message = ChangeDigest.Build(result, db.Name, db.IsProduction);
            if (message is null)
            {
                continue;
            }

            try
            {
                await notifier.SendAsync(message, ct);
                emailsSent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // The changes are already committed to the vault; only the alert is lost.
                logger.LogError(ex, "Could not send the change email for {Database}. Changes are committed; email skipped",
                    db.Name);
            }
        }

        return new CycleSummary(succeeded, failed, emailsSent);
    }

    /// <summary>
    /// Edge case 5: if the worker was down, the first run catches up. Say so, because versions in between
    /// were never captured (polling only sees the latest state).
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