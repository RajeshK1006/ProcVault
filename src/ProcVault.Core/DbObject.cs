namespace ProcVault.Core;

/// <summary>
/// One programmable object (procedure, view, function, trigger) as read from the SQL Server catalog.
/// All timestamps are UTC (edge case 8).
/// </summary>
public sealed record DbObject(
    int ObjectId,
    string SchemaName,
    string Name,
    string TypeCode,
    DateTime CreatedUtc,
    DateTime ModifiedUtc,
    string? Definition)
{
    public string FullName => $"[{SchemaName}].[{Name}]";

    /// <summary>
    /// Objects created WITH ENCRYPTION have a row in sys.sql_modules but a NULL definition (edge case 4).
    /// </summary>
    public bool IsEncrypted => Definition is null;


    public string TypeName => ObjectTypes.ToName(TypeCode);
}
