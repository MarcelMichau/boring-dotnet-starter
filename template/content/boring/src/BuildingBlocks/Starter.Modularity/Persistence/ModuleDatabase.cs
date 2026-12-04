using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Starter.Modularity.Idempotency;
using Starter.SharedKernel;

namespace Starter.Modularity.Persistence;

/// <summary>
/// One Azure SQL database, one schema per module (design-solution-layout.md). Each module registers its DbContext
/// through <see cref="AddModuleDbContext{TContext}"/>, so every module gets the same interceptor, history table
/// placement, health check, retries and telemetry.
/// </summary>
public static class ModuleDatabase
{
    /// <summary>The connection name the AppHost wires (<c>ConnectionStrings__app-db</c>).</summary>
    public const string ConnectionName = "app-db";

    public static IHostApplicationBuilder AddModuleDbContext<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        builder.Services.AddCurrentActor();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddDbContext<TContext>((services, options) => options
            .UseSqlServer(builder.Configuration.GetConnectionString(ConnectionName), sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", schema))
            .AddInterceptors(new DomainEventsAndAuditInterceptor(services, services.GetRequiredService<ICurrentActor>(), services.GetRequiredService<TimeProvider>())));

        // Aspire's documented way to add health checks, retries and telemetry to a context we register ourselves.
        builder.EnrichSqlServerDbContext<TContext>();
        return builder;
    }

    /// <summary>The <c>platform</c> schema (idempotency records), owned by Starter.Modularity. Added by AddApiPlatform.</summary>
    public static IHostApplicationBuilder AddPlatformDatabase(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddDbContext<PlatformDbContext>(options => options.UseSqlServer(
            builder.Configuration.GetConnectionString(ConnectionName),
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformDbContext.Schema)));
        builder.EnrichSqlServerDbContext<PlatformDbContext>();
        return builder;
    }

    /// <summary>
    /// Registers a DbContext whose migrations the MigrationService applies, in registration order
    /// (a module's <c>IModule.AddMigrations</c> calls this).
    /// </summary>
    public static IHostApplicationBuilder AddMigrations<TContext>(this IHostApplicationBuilder builder) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<IDatabaseMigration, DatabaseMigration<TContext>>();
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

    /// <summary>
    /// Conventions every module model shares: aggregates' domain events aren't mapped. Call from
    /// <c>ConfigureConventions</c>.
    /// </summary>
    public static ModelConfigurationBuilder AddModuleConventions(this ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.IgnoreAny<IReadOnlyList<IDomainEvent>>();
        return configurationBuilder;
    }

    /// <summary>
    /// Maps each aggregate's <see cref="AggregateRoot.RowVersion"/> as a SQL rowversion concurrency token. Call at the
    /// end of <c>OnModelCreating</c>.
    /// </summary>
    public static ModelBuilder MapAggregateRowVersions(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(t => t.ClrType.IsAssignableTo(typeof(AggregateRoot)) && !t.IsOwned()))
        {
            modelBuilder.Entity(entityType.ClrType).Property(nameof(AggregateRoot.RowVersion)).IsRowVersion();
        }

        return modelBuilder;
    }
}

/// <summary>One DbContext's migrations, applied by the MigrationService.</summary>
public interface IDatabaseMigration
{
    string Name { get; }

    Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class DatabaseMigration<TContext> : IDatabaseMigration where TContext : DbContext
{
    public string Name => typeof(TContext).Name;

    public async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

        // Aspire's EnrichSqlServerDbContext enables retries; migrations open their own transactions, so they run
        // inside the execution strategy as one retriable unit.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(db, (context, ct) => context.Database.MigrateAsync(ct), cancellationToken);
        return pending;
    }
}
