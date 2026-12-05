using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ProcVault.Core;
using ProcVault.Infrastructure;

// ---------------------------------------------------------------------------
// Configuration. Later sources override earlier ones:
//   appsettings.json        committed; no passwords (Windows auth only)
//   appsettings.Local.json  git-ignored; your machine-specific overrides
//   user secrets            outside the repo; for connection strings with passwords
//   environment variables   PROCVAULT_ prefix, e.g. PROCVAULT_ConnectionStrings__Demo
// ---------------------------------------------------------------------------
var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddJsonFile("appsettings.Local.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables(prefix: "PROCVAULT_")
    .Build();

// ---------------------------------------------------------------------------
// Logging: code logs through ILogger; log4net writes the output.
// Levels are decided in log4net.config, so ILogger passes everything through.
// ---------------------------------------------------------------------------
var log4NetConfig = Path.Combine(AppContext.BaseDirectory, config["Logging:Log4NetConfigFile"] ?? "log4net.config");

using var loggerFactory = LoggerFactory.Create(builder => builder
    .SetMinimumLevel(LogLevel.Trace)
    .AddLog4Net(log4NetConfig));

var log = loggerFactory.CreateLogger("ProcVault");

var connectionString = config.GetConnectionString("Demo");
if (string.IsNullOrWhiteSpace(connectionString))
{
    log.LogError("No connection string 'Demo' found in appsettings.json, appsettings.Local.json, user secrets or environment variables");
    return 1;
}

// Log where we connect, never the full connection string (it may contain a password).
var target = new SqlConnectionStringBuilder(connectionString);
log.LogInformation("ProcVault starting. Target: {Server}/{Database}", target.DataSource, target.InitialCatalog);

// The vault (git repo with the .sql history) lives OUTSIDE this source repo: it holds database code,
// which must never end up on GitHub. Default: %LOCALAPPDATA%\ProcVault\vault
var vaultPath = config["Vault:Path"];
if (string.IsNullOrWhiteSpace(vaultPath))
{
    vaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProcVault", "vault");
}

var catalog = new CatalogReader(
    () => new SqlConnection(connectionString),
    loggerFactory.CreateLogger<CatalogReader>());

var command = args.FirstOrDefault() ?? "list";

try
{
    switch (command)
    {
        case "list":
            PrintObjects(await catalog.ReadAsync());
            return 0;

        case "snapshot":
            var snapshot = new SnapshotService(
                catalog,
                new VaultStore(vaultPath),
                new GitVersionControl(vaultPath),
                TimeProvider.System,
                loggerFactory.CreateLogger<SnapshotService>());

            var result = await snapshot.RunAsync(new DatabaseTarget(target.DataSource, target.InitialCatalog));
            PrintSnapshot(result, vaultPath);
            return 0;

        default:
            log.LogError("Unknown command '{Command}'. Available: list, snapshot", command);
            return 1;
    }
}
catch (SqlException ex)
{
    log.LogError(ex, "SQL Server error while running '{Command}': {Message}", command, ex.Message);
    return 2;
}
catch (Exception ex)
{
    log.LogCritical(ex, "Unexpected error while running '{Command}'", command);
    return 3;
}

static void PrintSnapshot(SnapshotResult result, string vaultPath)
{
    Console.WriteLine();
    if (result.IsBaseline)
    {
        Console.WriteLine($"Baseline created: {result.ObjectCount} objects saved to {vaultPath}");
        return;
    }

    if (result.Changes.Count == 0)
    {
        Console.WriteLine($"No changes. {result.ObjectCount} objects checked.");
        return;
    }

    Console.WriteLine($"{result.Changes.Count} change(s), {result.CommitCount} commit(s):");
    foreach (var change in result.Changes)
    {
        var detail = change.Kind == ChangeKind.Renamed ? $"  (was {change.Previous!.FullName})" : "";
        Console.WriteLine($"  {change.Kind,-10} {change.FullName}{detail}");
    }
}

static void PrintObjects(IReadOnlyList<DbObject> objects)
{
    Console.WriteLine();
    Console.WriteLine($"{"Object",-40} {"Type",-22} {"Modified (UTC)",-20} {"Definition",10}");
    Console.WriteLine(new string('-', 95));

    foreach (var o in objects)
    {
        var definition = o.IsEncrypted ? "ENCRYPTED" : $"{o.Definition!.Length} chars";
        Console.WriteLine($"{o.FullName,-40} {o.TypeName,-22} {o.ModifiedUtc:yyyy-MM-dd HH:mm:ss} {definition,10}");
    }

    Console.WriteLine();
    Console.WriteLine($"{objects.Count} objects, {objects.Count(o => o.IsEncrypted)} encrypted.");
}