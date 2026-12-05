namespace ProcVault.Core;

/// <summary>What ProcVault remembers about one object between runs.</summary>
public sealed record TrackedObject(
    int ObjectId,
    string FullName,
    string TypeCode,
    string Hash,
    DateTime ModifiedUtc,
    string Path);

/// <summary>Saved after every run, per database. No state file means the next run is the baseline.</summary>
public sealed record VaultState(DateTime LastRunUtc, IReadOnlyList<TrackedObject> Objects);