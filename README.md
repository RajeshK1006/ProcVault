# ProcVault

Automatic version history for SQL Server stored procedures, views and functions edited directly in SSMS.

> Work in progress. Full README (demo GIF, architecture, limitations) comes in the final build stage.

## Run it locally

1. In SSMS, run `db/01_create_database.sql`, then `db/02_seed_objects.sql`.
2. Check the connection string in `src/ProcVault.Cli/appsettings.json`. The default uses Windows
   authentication on `localhost`. For SQL Express use `Server=localhost\\SQLEXPRESS`.
   - Machine-specific changes go in `src/ProcVault.Cli/appsettings.Local.json` (git-ignored).
   - Connection strings with a password go in user secrets, never in a committed file:
     ```
     dotnet user-secrets set "ConnectionStrings:Demo" "<connection string>" --project src/ProcVault.Cli
     ```
3. List tracked objects:
   ```
   dotnet run --project src/ProcVault.Cli -- list
   ```
   Logs go to the console (INFO+) and to `logs/procvault.log` next to the executable (DEBUG+).
4. Run tests: `dotnet test`
