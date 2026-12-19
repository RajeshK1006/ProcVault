using System.Data.Common;
using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

/// <summary>
/// Reads dbo.ProcVaultDdlAudit and checks that the audit trigger is in place.
/// Needs SELECT on the audit table and VIEW DEFINITION on the database. Never writes.
/// </summary>
public sealed class DdlEventReader(Func<DbConnection> connectionFactory, ILogger<DdlEventReader> logger) : IDdlEventSource
{
    internal const string HealthQuery = $"""
        SELECT  CASE WHEN OBJECT_ID(N'{EventModeSchema.AuditTable}', N'U') IS NULL THEN 1 ELSE 0 END,
                (SELECT TOP (1) CAST(t.is_disabled AS int)
                 FROM sys.triggers AS t
                 WHERE t.parent_class = 0 AND t.name = N'{EventModeSchema.TriggerName}');
        """;

    internal const string LastIdQuery = $"SELECT ISNULL(MAX(Id), 0) FROM {EventModeSchema.AuditTable};";

    internal const string ReadQuery = $"""
        SELECT TOP (@maxCount)
                Id, EventTimeUtc, EventType, SchemaName, ObjectName, ObjectType, NewObjectName,
                LoginName, HostName, ProgramName, CommandText
        FROM    {EventModeSchema.AuditTable}
        WHERE   Id > @afterId
        ORDER BY Id;
        """;

    public async Task<AuditHealth> CheckHealthAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = HealthQuery;

        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        var tableMissing = reader.GetInt32(0) == 1;
        int? triggerDisabled = reader.IsDBNull(1) ? null : reader.GetInt32(1);

        return tableMissing ? AuditHealth.TableMissing
            : triggerDisabled is null ? AuditHealth.TriggerMissing
            : triggerDisabled == 1 ? AuditHealth.TriggerDisabled
            : AuditHealth.Ok;
    }

    public async Task<long> GetLastIdAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = LastIdQuery;

        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    public async Task<IReadOnlyList<DdlEvent>> ReadAfterAsync(long afterId, int maxCount, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = ReadQuery;
        AddParameter(command, "@afterId", afterId);
        AddParameter(command, "@maxCount", maxCount);

        await using var reader = await command.ExecuteReaderAsync(ct);

        var events = new List<DdlEvent>();
        while (await reader.ReadAsync(ct))
        {
            events.Add(new DdlEvent(
                Id: reader.GetInt64(0),
                EventTimeUtc: DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc),
                EventType: reader.GetString(2),
                SchemaName: NullableString(reader, 3),
                ObjectName: NullableString(reader, 4),
                ObjectType: NullableString(reader, 5),
                NewObjectName: NullableString(reader, 6),
                LoginName: reader.GetString(7),
                HostName: NullableString(reader, 8),
                ProgramName: NullableString(reader, 9),
                CommandText: NullableString(reader, 10)));
        }

        logger.LogDebug("Read {Count} audit event(s) after Id {AfterId}", events.Count, afterId);
        return events;
    }

    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var connection = connectionFactory();
        await connection.OpenAsync(ct);
        return connection;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string? NullableString(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}