using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Starter.Messaging;
using Starter.Modularity;
using Starter.Modularity.Persistence;
using Starter.Orders.Domain;
using Starter.Orders.Persistence.Configurations;
using Starter.SharedKernel;

namespace Starter.Orders.Persistence;

internal union OrderForChange(Order, NotFoundError, PreconditionFailedError);

internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public const string Schema = "orders";

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public async Task<OrderForChange> LoadForChangeAsync(OrderId id, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var order = await Orders.SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (order is null)
        {
            return new NotFoundError("order", id.ToString());
        }

        if (!ifMatch.Matches(order))
        {
            return new PreconditionFailedError("order", id.ToString());
        }

        this.UseExpectedVersion(order, ifMatch);
        return order;
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.AddModuleConventions();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new OrderConfiguration());
        modelBuilder.AddOutbox().AddInbox().AddAuditEntries();
        modelBuilder.MapAggregateRowVersions();
    }
}

internal sealed class OrdersDbContextDesignTimeFactory : IDesignTimeDbContextFactory<OrdersDbContext>
{
    public OrdersDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OrdersDbContext>()
            .UseSqlServer("Server=design-time-only", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", OrdersDbContext.Schema))
            .Options);
}
