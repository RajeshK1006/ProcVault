namespace ProcVault.Core;

public enum ChangeKind
{
    Added,
    Modified,
    Dropped,

    /// <summary>Same object_id, different name (sp_rename) or different file path.</summary>
    Renamed,

    /// <summary>
    /// Same name, new object_id: it was dropped and created again rather than altered.
    /// Worth flagging, because DROP + CREATE loses GRANT permissions while ALTER keeps them.
    /// </summary>
    Recreated,
}

public sealed record ObjectChange(
    ChangeKind Kind,
    string Path,
    DbObject? Current,
    TrackedObject? Previous,
    string? OldPath = null)
{
    public string FullName => Current?.FullName ?? Previous!.FullName;
}

public sealed record ChangeSet(IReadOnlyList<ObjectChange> Changes, int UnchangedCount)
{
    public bool HasChanges => Changes.Count > 0;
}

/// <summary>
/// Pure comparison of "what the database has now" against "what we saved last time".
/// No I/O, so every rule here is unit-tested.
/// </summary>
public static class ChangeDetector
{
    public static ChangeSet Detect(
        IReadOnlyList<DbObject> current,
        IReadOnlyDictionary<int, string> currentPaths,
        IReadOnlyList<TrackedObject> previous)
    {
        // Objects are matched by object_id, not by name: an ALTER keeps the id, so a rename
        // shows up as a rename instead of a drop + add.
        var previousById = previous.ToDictionary(p => p.ObjectId);
        var currentIds = current.Select(c => c.ObjectId).ToHashSet();

        // Previous objects whose id is gone. Kept by name so a re-created object can be paired with them.
        var droppedByName = previous
            .Where(p => !currentIds.Contains(p.ObjectId))
            .ToDictionary(p => p.FullName, StringComparer.Ordinal);

        var changes = new List<ObjectChange>();
        var unchanged = 0;

        foreach (var obj in current)
        {
            var path = currentPaths[obj.ObjectId];

            if (previousById.TryGetValue(obj.ObjectId, out var prev))
            {
                if (prev.FullName != obj.FullName || prev.Path != path)
                {
                    changes.Add(new ObjectChange(ChangeKind.Renamed, path, obj, prev, prev.Path));
                }
                else if (prev.Hash != DefinitionHasher.Hash(obj))
                {
                    changes.Add(new ObjectChange(ChangeKind.Modified, path, obj, prev));
                }
                else
                {
                    unchanged++;
                }
            }
            else if (droppedByName.Remove(obj.FullName, out var old))
            {
                changes.Add(new ObjectChange(ChangeKind.Recreated, path, obj, old, old.Path == path ? null : old.Path));
            }
            else
            {
                changes.Add(new ObjectChange(ChangeKind.Added, path, obj, null));
            }
        }

        changes.AddRange(droppedByName.Values.Select(d => new ObjectChange(ChangeKind.Dropped, d.Path, null, d)));

        // Commit in the order things happened. Drops have no timestamp, so they go first.
        var ordered = changes
            .OrderBy(c => c.Kind == ChangeKind.Dropped ? 0 : 1)
            .ThenBy(c => c.Current?.ModifiedUtc ?? DateTime.MinValue)
            .ThenBy(c => c.Path, StringComparer.Ordinal)
            .ToList();

        return new ChangeSet(ordered, unchanged);
    }
}