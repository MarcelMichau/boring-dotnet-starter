using Starter.MigrationService;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddHostedService<MigrationRunner>();

// Modules: one explicit line per module (`dotnet new boring-module` prints it), e.g.
// builder.AddOrdersMigrations();

builder.Build().Run();
