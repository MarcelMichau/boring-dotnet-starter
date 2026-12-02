namespace Starter.AppHost.Infrastructure;

internal static class Compute
{
    /// <summary>
    /// The application's processes: the migration service, the API and the Worker.
    /// </summary>
    public static void AddCompute(this IDistributedApplicationBuilder builder, EnvironmentProfile profile, IResourceBuilder<IResourceWithConnectionString> database)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var migrations = builder.AddDotnetProject("migrations", "../Starter.MigrationService/Starter.MigrationService.csproj")
            .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment)
            .WithReference(database)
            .WaitFor(database);

        builder.AddDotnetProject("api", "../Starter.Api/Starter.Api.csproj")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", profile.AppEnvironment)
            .WithReference(database)
            .WithHttpHealthCheck("/health/ready")
            .WaitForCompletion(migrations);   // local run; in Azure the run-migrations pipeline step orders it (S05)

        builder.AddDotnetProject("worker", "../Starter.Worker/Starter.Worker.csproj")
            .WithEnvironment("DOTNET_ENVIRONMENT", profile.AppEnvironment)
            .WithReference(database)
            .WaitForCompletion(migrations);

        // TODO(phase 3): Container Apps environment, identities, role assignments, ingress (+ dev IP rules),
        // the migrations job + run-migrations pipeline step (Migrations.cs), scale rules and jobs.
    }
}
