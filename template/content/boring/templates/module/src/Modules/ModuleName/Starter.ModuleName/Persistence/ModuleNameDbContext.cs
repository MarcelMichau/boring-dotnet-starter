using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Starter.Messaging;
using Starter.Modularity.Persistence;
//-:cnd:noEmit
#if (withExample)
using Starter.ModuleName.Domain;
using Starter.ModuleName.Persistence.Configurations;
#endif
//+:cnd:noEmit

namespace Starter.ModuleName.Persistence;

internal sealed class ModuleNameDbContext(DbContextOptions<ModuleNameDbContext> options) : DbContext(options)
{
    public const string Schema = "modulename";

//-:cnd:noEmit
#if (withExample)
    public DbSet<ModuleNameItem> Items => Set<ModuleNameItem>();

#endif
//+:cnd:noEmit
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.AddModuleConventions();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
//-:cnd:noEmit
#if (withExample)
        modelBuilder.ApplyConfiguration(new ModuleNameItemConfiguration());
#endif
//+:cnd:noEmit
        modelBuilder.AddOutbox().AddInbox().AddAuditEntries();
        modelBuilder.MapAggregateRowVersions();
    }
}

internal sealed class ModuleNameDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ModuleNameDbContext>
{
    public ModuleNameDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ModuleNameDbContext>()
            .UseSqlServer("Server=design-time-only", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ModuleNameDbContext.Schema))
            .Options);
}
