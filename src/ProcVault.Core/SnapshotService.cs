using Microsoft.Extensions.Logging;

namespace ProcVault.Core;

public sealed record SnapshotResult(
    DatabaseTarget Target,
    bool IsBaseline,
    int ObjectCount,
    IReadOnlyList<ObjectChange> Changes,
    int CommitCount,
    DateTime? PreviousRunUtc);

/// <summary>
/// Snapshot mode: read the catalog, compare with the saved state, write changed files and commit each change.
/// </summary>
/// <remarks>
/// Safe to re-run after a crash: files are rewritten with identical content, git finds nothing to commit,
/// and the state is saved at the end. Nothing is committed twice.
/// </remarks>
public sealed class SnapshotService(
    ICatalogReader catalog,
    VaultStore vault,
    IVersionControl versionControl,
    TimeProvider clock,
    ILogger<SnapshotService> logger)
{
    private const string AuthorName = "ProcVault";
    private const string AuthorEmail = "procvault@localhost";

    public async Task<SnapshotResult> RunAsync(DatabaseTarget target, CancellationToken ct = default)
    {
        var objects = await catalog.ReadAsync(ct);
        var paths = VaultLayout.AssignPaths(target, objects);
        var now = clock.GetUtcNow();

        vault.EnsureInitialized();
        versionControl.EnsureRepository();

        var previous = vault.LoadState(target);

        var result = previous is null
            ? Baseline(target, objects, paths, now)
            : ApplyChanges(target, objects, paths, previous, now);

        vault.SaveState(target, BuildState(objects, paths, now, previous?.LastEventId ?? 0));
        return result;
    }

    /// <summary>First run: save every object in one commit. No per-object changes, so no alerts (edge case 2).</summary>
    private SnapshotResult Baseline(
        DatabaseTarget target,
        IReadOnlyList<DbObject> objects,
        IReadOnlyDictionary<int, string> paths,
        DateTimeOffset now)
    {
        foreach (var obj in objects)
        {
            vault.WriteFile(paths[obj.ObjectId], VaultLayout.Render(obj));
        }

        var committed = versionControl.CommitAll(new VaultCommit(
            $"Baseline {target.Label}: {objects.Count} objects",
            AuthorName, AuthorEmail, now));

        logger.LogInformation("Baseline for {Target}: {Count} objects saved", target.Label, objects.Count);
        return new SnapshotResult(target, IsBaseline: true, objects.Count, [], committed ? 1 : 0, PreviousRunUtc: null);
    }

    private SnapshotResult ApplyChanges(
        DatabaseTarget target,
        IReadOnlyList<DbObject> objects,
        IReadOnlyDictionary<int, string> paths,
        VaultState previous,
        DateTimeOffset now)
    {
        var changeSet = ChangeDetector.Detect(objects, paths, previous.Objects);

        // Never delete a path that a current object is using (e.g. a renamed object's old name was re-used).
        var pathsInUse = paths.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Only changes that produced a commit are reported. In event mode the events usually commit first,
        // so when the snapshot runs afterwards the file already has that content: git finds nothing to
        // commit and the change isn't reported (or emailed) twice.
        var committed = new List<ObjectChange>();
        foreach (var change in changeSet.Changes)
        {
            Apply(change, pathsInUse);

            if (versionControl.CommitAll(BuildCommit(target, change, now)))
            {
                committed.Add(change);
                logger.LogInformation("{Kind} {Object} in {Target}", change.Kind, change.FullName, target.Label);
            }
        }

        logger.LogInformation("{Target}: {Changes} changes, {Unchanged} unchanged, {Commits} commits",
            target.Label, committed.Count, changeSet.UnchangedCount, committed.Count);

        return new SnapshotResult(target, IsBaseline: false, objects.Count, committed, committed.Count, previous.LastRunUtc);
    }

    private void Apply(ObjectChange change, HashSet<string> pathsInUse)
    {
        if (change.Kind == ChangeKind.Dropped)
        {
            if (!pathsInUse.Contains(change.Path))
            {
                vault.DeleteFile(change.Path);
            }

            return;
        }

        vault.WriteFile(change.Path, VaultLayout.Render(change.Current!));

        if (change.OldPath is not null && !pathsInUse.Contains(change.OldPath))
        {
            vault.DeleteFile(change.OldPath);
        }
    }

    private static VaultCommit BuildCommit(DatabaseTarget target, ObjectChange change, DateTimeOffset now)
    {
        var subject = change.Kind switch
        {
            ChangeKind.Added => $"CREATE {change.FullName}",
            ChangeKind.Modified => $"ALTER {change.FullName}",
            ChangeKind.Dropped => $"DROP {change.FullName}",
            ChangeKind.Renamed => $"RENAME {change.Previous!.FullName} -> {change.FullName}",
            ChangeKind.Recreated => $"RECREATE {change.FullName} (dropped and created again: check permissions)",
            _ => change.FullName,
        };

        var typeCode = change.Current?.TypeCode ?? change.Previous!.TypeCode;
        var body = $"""
            Database: {target.Label}
            Type: {ObjectTypes.ToName(typeCode)}
            Object ID: {change.Current?.ObjectId ?? change.Previous!.ObjectId}
            Modified (UTC): {(change.Current is null ? "unknown (dropped)" : change.Current.ModifiedUtc.ToString("yyyy-MM-dd HH:mm:ss"))}
            Detected by ProcVault snapshot mode.
            """;

        // The commit is dated when SQL Server says the change happened, not when we noticed it.
        // Drops have no timestamp, so they use the detection time.
        var authoredAt = change.Current is null
            ? now
            : new DateTimeOffset(change.Current.ModifiedUtc, TimeSpan.Zero);

        return new VaultCommit($"{subject}\n\n{body}", AuthorName, AuthorEmail, authoredAt);
    }

    private static VaultState BuildState(
        IReadOnlyList<DbObject> objects,
        IReadOnlyDictionary<int, string> paths,
        DateTimeOffset now,
        long lastEventId) =>
        new(now.UtcDateTime, objects
            .Select(o => new TrackedObject(o.ObjectId, o.FullName, o.TypeCode, DefinitionHasher.Hash(o), o.ModifiedUtc, paths[o.ObjectId]))
            .ToList(),
            lastEventId);
}