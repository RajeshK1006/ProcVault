using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using ProcVault.Core;

// Configuration: user secrets (local dev) + environment variables (PROCVAULT_ prefix).
// No connection string is ever stored in the repo (edge case 12).
var config = new ConfigurationBuilder()
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables(prefix: "PROCVAULT_")
    .Build();

var connectionString = config.GetConnectionString("Demo");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("""
        No connection string found. Set one with:
          dotnet user-secrets set "ConnectionStrings:Demo" "Server=localhost;Database=ProcVaultDemo;Trusted_Connection=True;TrustServerCertificate=True" --project src/ProcVault.Cli
        """);
    return 1;
}

var command = args.FirstOrDefault() ?? "list";

switch (command)
{
    case "list":
        var reader = new CatalogReader(() => new SqlConnection(connectionString));
        var objects = await reader.ReadAsync();
        PrintObjects(objects);
        return 0;

    default:
        Console.Error.WriteLine($"Unknown command '{command}'. Available: list");
        return 1;
}

static void PrintObjects(IReadOnlyList<DbObject> objects)
{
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
