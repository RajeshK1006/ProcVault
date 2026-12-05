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
        var root = $"{Sanitize(target.Server)}/{Sanitize(target.Database)}";

        var basePaths = objects
            .Select(o => (o.ObjectId, Path: $"{root}/{Sanitize(o.SchemaName)}/{TypeFolder(o.TypeCode)}/{Sanitize(o.Name)}"))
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
    /// File content for an object: the normalized definition, so a restored file is exactly runnable.
    /// Encrypted objects get a comment instead, because their text cannot be read (edge case 4).
    /// </summary>
    public static string Render(DbObject obj) => obj.IsEncrypted
        ? $"-- {obj.FullName} is encrypted (WITH ENCRYPTION); its definition cannot be read.\n" +
          $"-- Last modified (UTC): {obj.ModifiedUtc:yyyy-MM-dd HH:mm:ss}\n"
        : DefinitionHasher.Normalize(obj.Definition!) + "\n";
}