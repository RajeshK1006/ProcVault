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
/// <param name="LastEventId">
/// Event mode only: Id of the last audit row processed. The next run reads rows after it, so a restart
/// continues exactly where it stopped. Defaults to 0 so state files written before event mode still load.
/// </param>
public sealed record VaultState(DateTime LastRunUtc, IReadOnlyList<TrackedObject> Objects, long LastEventId = 0);