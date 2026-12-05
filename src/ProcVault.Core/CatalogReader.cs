using System.Data.Common;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

/// <summary>
/// Reads every tracked object and its definition from the SQL Server system catalog.
/// Needs only VIEW DEFINITION permission: it never writes to the database.
/// </summary>
/// <remarks>
/// Depends on <see cref="DbConnection"/> rather than SqlConnection so Core has no SQL Server
/// package dependency and can be tested with a fake connection.
/// </remarks>
public sealed class CatalogReader(Func<DbConnection> connectionFactory, ILogger<CatalogReader> logger): ICatalogReader
{
    // sys.objects stores create_date / modify_date in the server's local time.
    // We shift them to UTC using the server's current offset (edge case 8).
    // Limitation: in time zones with daylight saving, objects modified before the last
    // DST switch shift by one hour. Fine for IST; documented in the README.
    internal const string Query = """
        DECLARE @offsetMinutes int = DATEDIFF(MINUTE, SYSDATETIME(), SYSUTCDATETIME());

        SELECT  o.object_id,
                s.name                                         AS schema_name,
                o.name,
                RTRIM(o.type)                                  AS type_code,
                DATEADD(MINUTE, @offsetMinutes, o.create_date) AS created_utc,
                DATEADD(MINUTE, @offsetMinutes, o.modify_date) AS modified_utc,
                m.definition
        FROM    sys.objects     AS o
        JOIN    sys.schemas     AS s ON s.schema_id = o.schema_id
        JOIN    sys.sql_modules AS m ON m.object_id = o.object_id
        WHERE   o.type IN ('P', 'V', 'FN', 'IF', 'TF', 'TR')
          AND   o.is_ms_shipped = 0
        ORDER BY s.name, o.name;
        """;

    public async Task<IReadOnlyList<DbObject>> ReadAsync(CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();

        await using var connection = connectionFactory();
        logger.LogDebug("Opening connection to {DataSource}/{Database}", connection.DataSource, connection.Database);
        await connection.OpenAsync(ct);

        await using var command = connection.CreateCommand();
        command.CommandText = Query;

        await using var reader = await command.ExecuteReaderAsync(ct);

        var objects = new List<DbObject>();
        while (await reader.ReadAsync(ct))
        {
            var obj = new DbObject(
                ObjectId: reader.GetInt32(0),
                SchemaName: reader.GetString(1),
                Name: reader.GetString(2),
                TypeCode: reader.GetString(3),
                CreatedUtc: DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc),
                ModifiedUtc: DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc),
                Definition: reader.IsDBNull(6) ? null : reader.GetString(6));

            if (obj.IsEncrypted)
            {
                logger.LogWarning("{Object} is encrypted; only metadata will be tracked", obj.FullName);
            }

            objects.Add(obj);
        }

        logger.LogInformation("Read {Count} objects from the catalog in {ElapsedMs} ms",
            objects.Count, stopwatch.ElapsedMilliseconds);

        return objects;
    }
}
