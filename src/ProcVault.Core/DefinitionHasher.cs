using System.Security.Cryptography;
using System.Text;

namespace ProcVault.Core;

/// <summary>
/// Decides whether a definition really changed.
/// modify_date tells us where to look; the hash decides whether it is a real change (edge case 1).
/// </summary>
public static class DefinitionHasher
{
    /// <summary>
    /// Normalizes text so cosmetic differences don't count as changes:
    /// CRLF / CR become LF (edge case 7), trailing spaces on each line are removed,
    /// and blank lines at the start and end are dropped. Indentation and everything else is kept.
    /// </summary>
    public static string Normalize(string definition)
    {
        var lines = definition
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.TrimEnd());

        return string.Join('\n', lines).Trim('\n');
    }

    /// <summary>
    /// SHA-256 of the normalized definition. Encrypted objects have no readable text,
    /// so their "hash" is their modify_date: the only signal we have that they changed (edge case 4).
    /// </summary>
    public static string Hash(DbObject obj)
    {
        if (obj.IsEncrypted)
        {
            return $"encrypted:{obj.ModifiedUtc:O}";
        }

        var bytes = Encoding.UTF8.GetBytes(Normalize(obj.Definition!));
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}