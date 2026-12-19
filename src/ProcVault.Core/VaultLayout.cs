namespace ProcVault.Core;

/// <summary>
/// How the vault repository is organised on disk:
/// <c>{server}/{database}/{schema}/{Procedures|Views|Functions|Triggers}/{name}.sql</c>
/// </summary>
public static class VaultLayout
{
    // Characters that are invalid in file names on Windows (and '/' on every OS).
    private static readonly char[] InvalidChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    // Windows refuses these as file names, even with an extension ("CON.sql").
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Turns any SQL Server name into a safe single path segment (edge case 6).</summary>
    public static string Sanitize(string segment)
    {
        var chars = segment.Select(c => c < 32 || InvalidChars.Contains(c) ? '_' : c).ToArray();

        // Windows silently strips trailing dots and spaces, which would make "a." and "a" the same file.
        var safe = new string(chars).TrimEnd('.', ' ');
        if (safe.Length == 0)
        {
            return "_";
        }

        var stem = safe.Split('.')[0];
        return ReservedNames.Contains(stem) ? "_" + safe : safe;
    }

    public static string TypeFolder(string typeCode) => typeCode switch
    {
        ObjectTypes.Procedure => "Procedures",
        ObjectTypes.View => "Views",
        ObjectTypes.ScalarFunction or ObjectTypes.InlineTableFunction or ObjectTypes.TableFunction => "Functions",
        ObjectTypes.Trigger => "Triggers",
        _ => "Other",
    };

    /// <summary>
    /// Assigns a relative path (forward slashes) to every object.
    /// If two objects end up with the same path, ignoring case (e.g. usp_x and USP_X in a case-sensitive
    /// database, or "a/b" and "a_b" after sanitizing), both get their object_id appended so neither
    /// overwrites the other (edge case 6).
    /// </summary>
    public static IReadOnlyDictionary<int, string> AssignPaths(DatabaseTarget target, IEnumerable<DbObject> objects)
    {
        var basePaths = objects
            .Select(o => (o.ObjectId, Path: BasePath(target, o.SchemaName, o.Name, o.TypeCode)))
            .ToList();

        var colliding = basePaths
            .GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(p => p.ObjectId))
            .ToHashSet();

        return basePaths.ToDictionary(
            p => p.ObjectId,
            p => colliding.Contains(p.ObjectId) ? $"{p.Path}~{p.ObjectId}.sql" : $"{p.Path}.sql");
    }

    /// <summary>
    /// Path for a single object, used by event mode (an audit event knows schema, name and type but no object_id).
    /// Same layout as <see cref="AssignPaths"/>, without the collision suffix.
    /// </summary>
    public static string PathFor(DatabaseTarget target, string schema, string name, string typeCode) =>
        $"{BasePath(target, schema, name, typeCode)}.sql";

    /// <summary>
    /// Maps the ObjectType of an audit event (PROCEDURE, VIEW, FUNCTION) to a sys.objects type code.
    /// All function kinds share the Functions folder, so FN stands in for IF and TF too.
    /// Returns null for types ProcVault doesn't track.
    /// </summary>
    public static string? TypeCodeFor(string? eventObjectType) => eventObjectType?.ToUpperInvariant() switch
    {
        "PROCEDURE" => ObjectTypes.Procedure,
        "VIEW" => ObjectTypes.View,
        "FUNCTION" => ObjectTypes.ScalarFunction,
        _ => null,
    };

    /// <summary>
    /// File content for an object: the normalized definition, so a restored file is exactly runnable.
    /// Encrypted objects get a comment instead, because their text cannot be read (edge case 4).
    /// </summary>
    public static string Render(DbObject obj) => obj.IsEncrypted
        ? RenderEncrypted(obj.FullName, obj.ModifiedUtc)
        : RenderDefinition(obj.Definition!);

    public static string RenderDefinition(string definition) => DefinitionHasher.Normalize(definition) + "\n";

    public static string RenderEncrypted(string fullName, DateTime modifiedUtc) =>
        $"-- {fullName} is encrypted (WITH ENCRYPTION); its definition cannot be read.\n" +
        $"-- Last modified (UTC): {modifiedUtc:yyyy-MM-dd HH:mm:ss}\n";

    private static string BasePath(DatabaseTarget target, string schema, string name, string typeCode) =>
        $"{Sanitize(target.Server)}/{Sanitize(target.Database)}/{Sanitize(schema)}/{TypeFolder(typeCode)}/{Sanitize(name)}";
}