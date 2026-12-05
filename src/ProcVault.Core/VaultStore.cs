using System.Text;
using System.Text.Json;

namespace ProcVault.Core;

/// <summary>
/// Reads and writes the vault folder: object files and per-database state.
/// State lives in <c>.procvault/</c>, which is git-ignored inside the vault.
/// </summary>
public sealed class VaultStore(string rootPath)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public string RootPath => rootPath;

    public void EnsureInitialized()
    {
        Directory.CreateDirectory(rootPath);

        var gitignore = Path.Combine(rootPath, ".gitignore");
        if (!File.Exists(gitignore))
        {
            File.WriteAllText(gitignore, ".procvault/\n", Utf8NoBom);
        }
    }

    public VaultState? LoadState(DatabaseTarget target)
    {
        var path = StatePath(target);
        return File.Exists(path)
            ? JsonSerializer.Deserialize<VaultState>(File.ReadAllText(path), JsonOptions)
            : null;
    }

    /// <summary>Writes to a temp file then swaps it in, so a crash mid-write never leaves corrupt state.</summary>
    public void SaveState(DatabaseTarget target, VaultState state)
    {
        var path = StatePath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, JsonOptions), Utf8NoBom);
        File.Move(temp, path, overwrite: true);
    }

    public void WriteFile(string relativePath, string content)
    {
        var full = FullPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, Utf8NoBom);
    }

    public void DeleteFile(string relativePath)
    {
        var full = FullPath(relativePath);
        if (File.Exists(full))
        {
            File.Delete(full);
        }
    }

    public bool FileExists(string relativePath) => File.Exists(FullPath(relativePath));

    public string ReadFile(string relativePath) => File.ReadAllText(FullPath(relativePath));

    private string FullPath(string relativePath) =>
        Path.Combine(rootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private string StatePath(DatabaseTarget target) =>
        Path.Combine(rootPath, ".procvault",
            $"{VaultLayout.Sanitize(target.Server)}__{VaultLayout.Sanitize(target.Database)}.json");
}