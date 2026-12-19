using System.Text.RegularExpressions;

namespace ProcVault.Core;

/// <summary>
/// Reading vault paths back into objects, and checking input that arrives over HTTP before it reaches git.
/// </summary>
public static partial class VaultPaths
{
    private static readonly Dictionary<string, string> TypeByFolder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Procedures"] = ObjectTypes.ToName(ObjectTypes.Procedure),
        ["Views"] = ObjectTypes.ToName(ObjectTypes.View),
        ["Functions"] = "Function",
        ["Triggers"] = ObjectTypes.ToName(ObjectTypes.Trigger),
    };

    /// <summary>
    /// Turns "server/database/schema/Procedures/name.sql" back into a <see cref="VaultObject"/>.
    /// Names are shown as stored in the vault, so a name that was sanitized for the file system
    /// (a slash became "_") is shown sanitized.
    /// </summary>
    public static VaultObject? TryParse(string path)
    {
        if (!IsSafeObjectPath(path))
        {
            return null;
        }

        var parts = path.Split('/');
        if (parts.Length != 5 || !TypeByFolder.TryGetValue(parts[3], out var typeName))
        {
            return null;
        }

        var name = parts[4][..^".sql".Length];
        return new VaultObject(path, parts[0], parts[1], parts[2], name, typeName);
    }

    /// <summary>
    /// A relative path with forward slashes, ending in .sql, with no empty, "." or ".." segments.
    /// The API only reads from git objects, never the file system, but input is still checked first.
    /// </summary>
    public static bool IsSafeObjectPath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && path.Length <= 1024
        && path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)
        && !path.Contains('\\')
        && !path.StartsWith('/')
        && path.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != "..");

    /// <summary>A full or abbreviated git commit id: 7 to 40 hex characters.</summary>
    public static bool IsValidSha(string? sha) => sha is not null && Sha().IsMatch(sha);

    [GeneratedRegex("^[0-9a-fA-F]{7,40}$")]
    private static partial Regex Sha();
}