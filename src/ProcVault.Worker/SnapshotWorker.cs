using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using ProcVault.Core;
using ProcVault.Infrastructure;

namespace ProcVault.Worker;

/// <summary>
/// The background loop: every IntervalSeconds, run one <see cref="SnapshotCycle"/> over all configured databases.
/// </summary>
/// <remarks>
/// PeriodicTimer never overlaps runs: if a cycle takes longer than the interval, the next one starts
/// right after it finishes instead of running two at once against the same vault.
/// </remarks>
public sealed class SnapshotWorker(
    IOptions<ProcVaultOptions> options,
    IConfiguration configuration,
    INotifier notifier,
    TimeProvider clock,
    ILoggerFactory loggerFactory,
    ILogger<SnapshotWorker> logger) : BackgroundService
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        var interval = TimeSpan.FromSeconds(settings.IntervalSeconds);
        if (interval < MinimumInterval)
        {
            logger.LogWarning("IntervalSeconds {Seconds} is too low; using {Minimum}s", settings.IntervalSeconds, MinimumInterval.TotalSeconds);
            interval = MinimumInterval;
        }

        var vaultPath = string.IsNullOrWhiteSpace(settings.VaultPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProcVault", "vault")
            : settings.VaultPath;

        var databases = BuildDatabases(settings, vaultPath);
        if (databases.Count == 0)
        {
            logger.LogError("No usable databases under ProcVault:Databases. The worker has nothing to do");
            return;
        }

        var cycle = new SnapshotCycle(databases, notifier, clock, interval, loggerFactory.CreateLogger<SnapshotCycle>());

        logger.LogInformation("ProcVault worker started: {Count} database(s), every {Seconds}s, vault at {VaultPath}",
            databases.Count, interval.TotalSeconds, vaultPath);

        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                var summary = await cycle.RunAsync(stoppingToken);
                logger.LogDebug("Cycle done: {Succeeded} ok, {Failed} failed, {Emails} email(s) sent",
                    summary.Succeeded, summary.Failed, summary.EmailsSent);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown (Ctrl+C or service stop).
        }

        logger.LogInformation("ProcVault worker stopped");
    }

    /// <summary>
    /// Turns the configured list into ready-to-run databases. A bad entry is logged and skipped,
    /// so one typo doesn't stop monitoring of the others.
    /// </summary>
    private List<MonitoredDatabase> BuildDatabases(ProcVaultOptions settings, string vaultPath)
    {
        // One vault and one git repo shared by all databases; each database has its own folder and state file.
        var vault = new VaultStore(vaultPath);
        var git = new GitVersionControl(vaultPath);

        var result = new List<MonitoredDatabase>();
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var db in settings.Databases.Where(d => d.Enabled))
        {
            var connectionString = configuration.GetConnectionString(db.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                logger.LogError("Database {Name}: connection string '{ConnectionStringName}' not found; skipped",
                    db.Name, db.ConnectionStringName);
                continue;
            }

            DatabaseTarget target;
            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString);
                target = new DatabaseTarget(builder.DataSource, builder.InitialCatalog);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
            {
                logger.LogError("Database {Name}: connection string is malformed ({Error}); skipped", db.Name, ex.Message);
                continue;
            }

            // Two entries pointing at the same database would fight over one state file.
            if (!seenTargets.Add(target.Label))
            {
                logger.LogError("Database {Name}: {Target} is already configured; skipped", db.Name, target.Label);
                continue;
            }

            var catalog = new CatalogReader(() => new SqlConnection(connectionString), loggerFactory.CreateLogger<CatalogReader>());
            var snapshot = new SnapshotService(catalog, vault, git, clock, loggerFactory.CreateLogger<SnapshotService>());

            EventModeService? events = null;
            if (db.Mode == MonitoringMode.Events)
            {
                var source = new DdlEventReader(() => new SqlConnection(connectionString), loggerFactory.CreateLogger<DdlEventReader>());
                events = new EventModeService(source, snapshot, vault, git, loggerFactory.CreateLogger<EventModeService>());
            }

            result.Add(new MonitoredDatabase(db.Name, db.IsProduction, target, snapshot, events));
            logger.LogInformation("Monitoring {Name} ({Target}) in {Mode} mode{Production}",
                db.Name, target.Label, db.Mode, db.IsProduction ? " [PRODUCTION]" : "");
        }

        return result;
    }
}