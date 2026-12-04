using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Starter.Modularity.Persistence;
using Starter.Platform.Idempotency;

namespace Starter.Platform.Persistence;

/// <summary>The <c>platform</c> schema and its migrations, next to the modules' (<see cref="ModuleDatabase"/>).</summary>
public static class PlatformDatabase
{
    /// <summary>The <c>platform</c> schema (idempotency records), owned by Starter.Platform. Added by AddApiPlatform.</summary>
    public static IHostApplicationBuilder AddPlatformDatabase(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddDbContext<PlatformDbContext>(options => options.UseSqlServer(
            builder.Configuration.GetConnectionString(ModuleDatabase.ConnectionName),
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformDbContext.Schema)));
        builder.EnrichSqlServerDbContext<PlatformDbContext>();
        return builder;
    }

    /// <summary>
    /// The platform schema's migrations; the MigrationService applies them before the modules'. Also the settings for
    /// joining the app identities to <see cref="AppRuntimeRole"/> afterwards.
    /// </summary>
    public static IHostApplicationBuilder AddPlatformMigrations(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<DatabaseOptions>().BindConfiguration(DatabaseOptions.SectionName).ValidateOnStart();
        builder.Services.TryAddSingleton<Microsoft.Extensions.Options.IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();
        return builder.AddPlatformDatabase().AddMigrations<PlatformDbContext>();
    }
}
