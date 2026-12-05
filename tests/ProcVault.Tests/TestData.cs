using ProcVault.Core;

namespace ProcVault.Tests;

internal static class TestData
{
    public static readonly DatabaseTarget Target = new("localhost", "ProcVaultDemo");
    public static readonly DateTime T0 = new(2026, 11, 29, 8, 0, 0, DateTimeKind.Utc);

    public static DbObject Proc(int id, string name, string? definition, DateTime? modified = null, string schema = "dbo") =>
        new(id, schema, name, ObjectTypes.Procedure, T0, modified ?? T0, definition);
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}