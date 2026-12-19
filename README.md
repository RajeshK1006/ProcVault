# \# ProcVault

# 

# Automatic version history for SQL Server stored procedures, views and functions, including the ones edited directly in SSMS.

# 

# ProcVault reads object definitions from the SQL Server catalog, commits every real change to a local git repository (the \*vault\*), and emails a digest when something changes. It only needs read access to the database.

# 

# > Work in progress. Demo GIF and architecture diagram coming soon.

# 

# \## What it does

# 

# \- \*\*Versions every change\*\* to procedures, views, functions and triggers: one git commit per change, dated when SQL Server changed the object

# \- \*\*Ignores false changes\*\*: an ALTER with identical text, or only whitespace / line-ending differences, produces no commit

# \- \*\*Recognises renames and re-creates\*\* by `object\_id`, and flags a DROP + CREATE because it loses GRANT permissions

# \- \*\*Watches several databases\*\* from a background service; one failing database never stops the others

# \- \*\*Sends one digest email per database\*\* when something changes: object names, change type and time, never SQL text; production databases are flagged

# \- \*\*Keeps database code local\*\*: the vault is never pushed anywhere

# 

# \## Projects

# 

# | Project | Purpose |

# |---|---|

# | `ProcVault.Core` | All logic: catalog reading, change detection, vault layout, snapshot cycle, email digest. No infrastructure packages |

# | `ProcVault.Infrastructure` | Git (LibGit2Sharp) and SMTP email (MailKit) |

# | `ProcVault.Cli` | Run `list` or a one-off `snapshot` by hand |

# | `ProcVault.Worker` | Background service (Windows Service ready) that snapshots on an interval and sends emails |

# | `ProcVault.Tests` | xUnit tests for Core |

# 

# \## Prerequisites

# 

# \- .NET 8 SDK

# \- SQL Server (Developer or Express edition) and SSMS

# \- Optional, for emails: \[smtp4dev](https://github.com/rnwood/smtp4dev), a local fake mail server: `dotnet tool install -g Rnwood.Smtp4dev`

# 

# \## 1. Create the demo database

# 

# In SSMS, run `db/01\_create\_database.sql`, then `db/02\_seed\_objects.sql`. This creates `ProcVaultDemo` with 16 objects, including deliberate edge cases (an encrypted procedure, a second schema, a name with a slash).

# 

# \## 2. Run the Cli (one-off)

# 

# Put machine-specific settings in `src/ProcVault.Cli/appsettings.Local.json` (git-ignored):

# 

# ```json

# {

# &#x20; "ConnectionStrings": {

# &#x20;   "Demo": "Server=localhost;Database=ProcVaultDemo;Trusted\_Connection=True;TrustServerCertificate=True;Application Name=ProcVault"

# &#x20; },

# &#x20; "Vault": { "Path": "C:\\\\ProcVault\\\\vault" }

# }

# ```

# 

# ```

# dotnet run --project src/ProcVault.Cli -- list

# dotnet run --project src/ProcVault.Cli -- snapshot

# ```

# 

# The first `snapshot` creates a baseline commit; later runs commit only real changes.

# 

# \## 3. Run the Worker (continuous)

# 

# Create `src/ProcVault.Worker/appsettings.Local.json` (git-ignored):

# 

# ```json

# {

# &#x20; "ProcVault": {

# &#x20;   "IntervalSeconds": 30,

# &#x20;   "VaultPath": "C:\\\\ProcVault\\\\vault",

# &#x20;   "Databases": \[

# &#x20;     { "Name": "Demo", "ConnectionStringName": "Demo", "IsProduction": false }

# &#x20;   ]

# &#x20; }

# }

# ```

# 

# Start smtp4dev in a separate terminal (`smtp4dev`), then run the Worker:

# 

# ```

# dotnet run --project src/ProcVault.Worker

# ```

# 

# ALTER a procedure in SSMS. Within one interval the Worker commits the change, and the digest email appears at http://localhost:5000.

# 

# Inspect the history in the vault:

# 

# ```

# cd C:\\ProcVault\\vault

# git log --oneline

# git log -p -- <server>/<database>/dbo/Procedures/<name>.sql

# ```

# 

# \## Configuration

# 

# Settings load in this order, later ones winning: `appsettings.json` → `appsettings.Local.json` → user secrets → environment variables.

# 

# | Setting | Default | Meaning |

# |---|---|---|

# | `ProcVault:IntervalSeconds` | `60` | Seconds between cycles (minimum 10) |

# | `ProcVault:VaultPath` | `%LOCALAPPDATA%\\ProcVault\\vault` | Local git repository for the history |

# | `ProcVault:Databases\[]` | Demo | `Name`, `ConnectionStringName`, `IsProduction`, `Enabled` |

# | `ProcVault:Email:\*` | smtp4dev on `localhost:25` | `Host`, `Port`, `UseStartTls`, `From`, `To`, `UserName`, `Password` |

# 

# Connection strings with passwords and SMTP credentials belong in user secrets, never in a committed file:

# 

# ```

# dotnet user-secrets set "ProcVault:Email:Password" "<password>" --project src/ProcVault.Worker

# ```

# 

# \## Tests

# 

# ```

# dotnet test

# ```

# 

# Coverage report:

# 

# ```

# dotnet tool restore

# dotnet test --collect:"XPlat Code Coverage"

# dotnet reportgenerator -reports:"tests/\*\*/TestResults/\*\*/coverage.cobertura.xml" -targetdir:coverage-report -reporttypes:Html

# ```

# 

# \## Current limitations

# 

# \- \*\*Polling sees states, not events.\*\* An object created and dropped between two cycles is never seen, and several ALTERs within one interval are saved as a single version.

# \- \*\*No "who".\*\* Snapshot mode can't tell which login made a change.

# \- \*\*Encrypted objects\*\* (`WITH ENCRYPTION`) are tracked by modify date only; their text can't be read.

# \- \*\*Tables and indexes\*\* are not tracked yet.

# 

# \## Roadmap

# 

# \- \*\*Event mode:\*\* a DDL trigger records every CREATE / ALTER / DROP as it happens, with the SQL login as the git author

# \- \*\*Web UI:\*\* object list, version timeline, side-by-side diff, copy-only restore

# \- \*\*CI:\*\* build and test on every push

# \- Later: audit-row retention, tables and indexes, approved-login warnings

# 

# \## License

# 

# MIT, see \[LICENSE.txt](LICENSE.txt).

