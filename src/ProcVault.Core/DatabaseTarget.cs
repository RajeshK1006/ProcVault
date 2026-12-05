namespace ProcVault.Core;

/// <summary>Identifies one tracked database: which server, which database.</summary>
public sealed record DatabaseTarget(string Server, string Database)
{
    public string Label => $"{Server}/{Database}";
}