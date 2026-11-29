# ProcVault

Automatic version history for SQL Server stored procedures, views and functions edited directly in SSMS.

> Work in progress. Full README (demo GIF, architecture, limitations) comes in the final build stage.

## Run it locally

1. In SSMS, run `db/01_create_database.sql`, then `db/02_seed_objects.sql`.
2. Store the connection string in user secrets (never in the repo):
   ```
   dotnet user-secrets set "ConnectionStrings:Demo" "Server=localhost;Database=ProcVaultDemo;Trusted_Connection=True;TrustServerCertificate=True" --project src/ProcVault.Cli
   ```
3. List tracked objects:
   ```
   dotnet run --project src/ProcVault.Cli -- list
   ```
4. Run tests: `dotnet test`
