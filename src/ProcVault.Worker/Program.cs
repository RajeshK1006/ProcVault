using Microsoft.Extensions.Options;
using ProcVault.Core;
using ProcVault.Infrastructure;
using ProcVault.Worker;

// The Generic Host: loads configuration (appsettings.json, appsettings.{Environment}.json,
// user secrets in Development, environment variables), sets up logging and dependency injection,
// and runs hosted services until Ctrl+C or a Windows Service stop.
var builder = Host.CreateApplicationBuilder(args);

// Machine-specific overrides (git-ignored), same convention as the Cli.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);

// When started by the Windows Service Control Manager: report status to it and use the
// install folder as the content root. When run from Visual Studio or a console: does nothing.
builder.Services.AddWindowsService(options => options.ServiceName = "ProcVault");

// Code logs through ILogger; log4net writes the files (same as the Cli).
builder.Logging.ClearProviders();
builder.Logging.AddLog4Net(Path.Combine(AppContext.BaseDirectory, "log4net.config"));

// "ProcVault" section -> ProcVaultOptions, injectable as IOptions<ProcVaultOptions>.
builder.Services.Configure<ProcVaultOptions>(builder.Configuration.GetSection(ProcVaultOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);

// Real email only when it's enabled and has recipients; otherwise just log what would be sent.
builder.Services.AddSingleton<INotifier>(services =>
{
    var email = services.GetRequiredService<IOptions<ProcVaultOptions>>().Value.Email;
    return email.Enabled && email.To.Count > 0
        ? new SmtpNotifier(email)
        : new NullNotifier(services.GetRequiredService<ILogger<NullNotifier>>());
});

builder.Services.AddHostedService<SnapshotWorker>();

builder.Build().Run();