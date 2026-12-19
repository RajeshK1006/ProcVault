namespace ProcVault.Core;

/// <summary>
/// Settings bound from the "ProcVault" section of appsettings.json.
/// Classes with setters (not records) because the configuration binder fills them property by property.
/// </summary>
public sealed class ProcVaultOptions
{
    public const string SectionName = "ProcVault";

    /// <summary>Seconds between snapshot cycles. Values under 10 are raised to 10.</summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Vault git repository. Empty = %LOCALAPPDATA%\ProcVault\vault.</summary>
    public string VaultPath { get; set; } = "";

    public List<DatabaseOptions> Databases { get; set; } = [];

    public EmailOptions Email { get; set; } = new();
}

public sealed class DatabaseOptions
{
    /// <summary>Friendly name used in logs and email subjects, e.g. "Plant".</summary>
    public string Name { get; set; } = "";

    /// <summary>Key under ConnectionStrings. The connection string itself never sits in this list.</summary>
    public string ConnectionStringName { get; set; } = "";

    /// <summary>Production databases get a "PROD" prefix in alert emails.</summary>
    public bool IsProduction { get; set; }

    public bool Enabled { get; set; } = true;
    /// <summary>
    /// Snapshot (default): read-only polling. Events: read the audit table written by the DDL trigger
    /// from db/03_event_mode.sql, so every change is captured with who made it.
    /// </summary>
    public MonitoringMode Mode { get; set; } = MonitoringMode.Snapshot;

}

public sealed class EmailOptions
{
    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public bool UseStartTls { get; set; }
    public string From { get; set; } = "procvault@localhost";
    public List<string> To { get; set; } = [];

    /// <summary>Leave empty for servers without authentication (like smtp4dev). Put real credentials in user secrets.</summary>
    public string? UserName { get; set; }
    public string? Password { get; set; }
}

public enum MonitoringMode
{
    Snapshot,
    Events,
}