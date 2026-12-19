namespace ProcVault.Core;

/// <summary>One row of dbo.ProcVaultDdlAudit: a single CREATE / ALTER / DROP / RENAME as it happened.</summary>
public sealed record DdlEvent(
    long Id,
    DateTime EventTimeUtc,
    string EventType,
    string? SchemaName,
    string? ObjectName,
    string? ObjectType,
    string? NewObjectName,
    string LoginName,
    string? HostName,
    string? ProgramName,
    string? CommandText)
{
    public string FullName => $"[{SchemaName}].[{ObjectName}]";
}

/// <summary>State of the audit objects in one database, checked every cycle.</summary>
public enum AuditHealth
{
    Ok,
    TableMissing,
    TriggerMissing,
    TriggerDisabled,
}

/// <summary>Names shared by db/03_event_mode.sql and the C# code.</summary>
public static class EventModeSchema
{
    public const string AuditTable = "dbo.ProcVaultDdlAudit";
    public const string TriggerName = "ProcVault_DdlAudit";
}

/// <summary>Where audit events come from. Abstracted so event processing can be tested without SQL Server.</summary>
public interface IDdlEventSource
{
    Task<AuditHealth> CheckHealthAsync(CancellationToken ct = default);

    /// <summary>Highest Id in the audit table, or 0 when it's empty.</summary>
    Task<long> GetLastIdAsync(CancellationToken ct = default);

    /// <summary>Events with Id greater than <paramref name="afterId"/>, oldest first, at most <paramref name="maxCount"/>.</summary>
    Task<IReadOnlyList<DdlEvent>> ReadAfterAsync(long afterId, int maxCount, CancellationToken ct = default);
}