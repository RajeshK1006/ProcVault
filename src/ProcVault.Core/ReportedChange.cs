namespace ProcVault.Core;

/// <summary>
/// One change as it appears in an email, whichever mode found it.
/// Event mode knows who and exactly when; snapshot mode usually doesn't.
/// </summary>
public sealed record ReportedChange(
    ChangeKind Kind,
    string FullName,
    string? PreviousFullName,
    DateTime? ChangedAtUtc,
    string? ChangedBy)
{
    public static ReportedChange From(ObjectChange change) => new(
        change.Kind,
        change.FullName,
        change.Previous?.FullName,
        change.Current?.ModifiedUtc,
        ChangedBy: null);
}