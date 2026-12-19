using Microsoft.AspNetCore.Http.HttpResults;
using ProcVault.Core;

namespace ProcVault.Api;

/// <summary>
/// The read-only HTTP API over the vault. Every endpoint reads git history; none can change
/// the vault or touch a database. Restoring a version means copying its text and running it
/// in SSMS by hand (edge case 9).
/// </summary>
public static class VaultEndpoints
{
    public static IEndpointRouteBuilder MapVaultEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api")
            .WithTags("Vault")
            .AddEndpointFilter(async (context, next) =>
            {
                // One check for every endpoint: no vault yet means the Worker hasn't run.
                var history = context.HttpContext.RequestServices.GetRequiredService<IVaultHistory>();
                return history.Exists
                    ? await next(context)
                    : Results.Problem(
                        title: "Vault not found",
                        detail: "No vault repository at the configured ProcVault:VaultPath. Run the Worker or the Cli snapshot first.",
                        statusCode: StatusCodes.Status503ServiceUnavailable);
            });

        Describe(api.MapGet("/databases", ListDatabases),
            "Databases in the vault, with how many objects each holds");

        Describe(api.MapGet("/databases/{server}/{database}/objects", ListObjects),
            "Procedures, views and functions of one database, as of the latest commit");

        Describe(api.MapGet("/history", GetHistory),
            "Every version of one object, newest first: who, when, what kind of change");

        Describe(api.MapGet("/content", GetContent),
            "The SQL text of one object at one version, ready to copy into SSMS");

        return app;
    }

    /// <summary>
    /// Swagger text for an endpoint. Every endpoint can also answer 503 (from the group's vault check),
    /// which Swagger can't see on its own, so it's declared here.
    /// </summary>
    private static void Describe(RouteHandlerBuilder endpoint, string summary) =>
        endpoint.WithSummary(summary).ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    /// <summary>GET /api/databases: every server/database folder in the vault, with its object count.</summary>
    private static Ok<IReadOnlyList<VaultDatabase>> ListDatabases(IVaultHistory history) =>
        TypedResults.Ok(history.ListDatabases());

    /// <summary>GET /api/databases/{server}/{database}/objects: the objects in the latest commit.</summary>
    private static Results<Ok<IReadOnlyList<VaultObject>>, NotFound> ListObjects(
        string server, string database, IVaultHistory history)
    {
        var objects = history.ListObjects(server, database);
        return objects.Count == 0 ? TypedResults.NotFound() : TypedResults.Ok(objects);
    }

    /// <summary>GET /api/history?path=...: every version of one object, newest first.</summary>
    private static Results<Ok<IReadOnlyList<ObjectVersion>>, ValidationProblem, NotFound> GetHistory(
        string? path, IVaultHistory history)
    {
        if (!VaultPaths.IsSafeObjectPath(path))
        {
            return Invalid("path", "Expected a vault path such as server/database/dbo/Procedures/usp_Name.sql.");
        }

        var versions = history.GetHistory(path!);
        return versions.Count == 0 ? TypedResults.NotFound() : TypedResults.Ok(versions);
    }

    /// <summary>GET /api/content?path=...&amp;sha=...: the object's SQL text at one version.</summary>
    private static Results<Ok<ObjectContent>, ValidationProblem, NotFound> GetContent(
        string? path, string? sha, IVaultHistory history)
    {
        if (!VaultPaths.IsSafeObjectPath(path))
        {
            return Invalid("path", "Expected a vault path such as server/database/dbo/Procedures/usp_Name.sql.");
        }

        if (!VaultPaths.IsValidSha(sha))
        {
            return Invalid("sha", "Expected a commit id: 7 to 40 hexadecimal characters.");
        }

        var content = history.GetContent(path!, sha!);
        return content is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new ObjectContent(path!, sha!, content));
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>Response body of GET /api/content.</summary>
public sealed record ObjectContent(string Path, string Sha, string Content);