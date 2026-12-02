namespace Starter.AppHost.Infrastructure;

internal static class Data
{
    /// <summary>The connection name every module DbContext reads (<c>ModuleDatabase.ConnectionName</c>).</summary>
    public const string DatabaseName = "app-db";

    /// <summary>
    /// One database, one schema per module (design-solution-layout.md). Locally: a SQL Server container with a data
    /// volume, so data survives restarts.
    /// </summary>
    public static IResourceBuilder<IResourceWithConnectionString> AddData(this IDistributedApplicationBuilder builder, EnvironmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        // TODO(phase 3): Azure SQL (Entra-only auth, private endpoint, serverless in dev) when profile.IsAzure.
        return builder.AddSqlServer("sql")
            .WithDataVolume()
            .AddDatabase(DatabaseName);
    }
}
