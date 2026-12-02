using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<OrdersDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("orders")));

var app = builder.Build();
app.MapPost("/orders/{id:guid}", async (Guid id, OrdersDbContext db, CancellationToken ct) =>
{
    db.Orders.Add(new Order(id));
    await db.SaveChangesAsync(ct);
    return TypedResults.NoContent();
});
app.MapGet("/orders/{id:guid}", async (Guid id, OrdersDbContext db, CancellationToken ct) =>
    await db.Orders.FindAsync([id], ct) is Order order
        ? Results.Ok(order.Id)
        : Results.NotFound());
app.Run();

public partial class Program;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Order>().ToTable("Orders", "orders");
}

public sealed record Order(Guid Id);
