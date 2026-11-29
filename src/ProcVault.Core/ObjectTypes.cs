namespace ProcVault.Core;

/// <summary>
/// sys.objects.type codes that ProcVault tracks. These are the object types that have a
/// text definition in sys.sql_modules. Tables and indexes are out of scope for v1.
/// </summary>
public static class ObjectTypes
{
    public const string Procedure = "P";
    public const string View = "V";
    public const string ScalarFunction = "FN";
    public const string InlineTableFunction = "IF";
    public const string TableFunction = "TF";
    public const string Trigger = "TR";

    public static readonly IReadOnlyList<string> Tracked =
        [Procedure, View, ScalarFunction, InlineTableFunction, TableFunction, Trigger];

    public static string ToName(string typeCode) => typeCode switch
    {

        Procedure => "Procedure",
        View => "View",
        ScalarFunction => "Scalar function",
        InlineTableFunction => "Inline table function",
        TableFunction => "Table function",
        Trigger => "Trigger",
        _ => typeCode,
    };
}
