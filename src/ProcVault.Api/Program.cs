using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using ProcVault.Api;
using ProcVault.Core;
using ProcVault.Infrastructure;


LibGit2Sharp.GlobalSettings.SetOwnerValidation(false);
var builder = WebApplication.CreateBuilder(args);

// Same conventions as the Worker: machine-specific settings in a git-ignored file.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);

builder.Logging.ClearProviders();
builder.Logging.AddLog4Net(Path.Combine(AppContext.BaseDirectory, "log4net.config"));

builder.Services.Configure<ProcVaultOptions>(builder.Configuration.GetSection(ProcVaultOptions.SectionName));

// The API reads the same vault the Worker writes. It needs no database connection at all.
builder.Services.AddSingleton<IVaultHistory>(services =>
{
    var vaultPath = services.GetRequiredService<IOptions<ProcVaultOptions>>().Value.VaultPath;
    if (string.IsNullOrWhiteSpace(vaultPath))
    {
        vaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProcVault", "vault");
    }

    return new GitVaultHistory(vaultPath);
});

// Enums as text ("Modified", "Event") rather than numbers, so the UI can show them directly.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Swashbuckle builds its schemas from the MVC JSON settings, so set the same converter there;
// otherwise Swagger would document enums as numbers while the API returns text.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Swagger: an interactive page listing every endpoint, generated from the code.
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options => options.SwaggerDoc("v1", new()
{
    Title = "ProcVault API",
    Version = "v1",
    Description = "Read-only version history of SQL Server procedures, views and functions, served from the ProcVault vault.",
}));

// Errors come back as RFC 7807 problem+json instead of HTML or stack traces.
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Development only: Swagger describes the whole API, which a production server shouldn't advertise.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapVaultEndpoints();

app.Run();