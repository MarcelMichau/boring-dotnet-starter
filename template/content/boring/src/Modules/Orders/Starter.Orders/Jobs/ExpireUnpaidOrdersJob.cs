using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Starter.Modularity.Jobs;
using Starter.Orders.Domain;
using Starter.Orders.Domain.Events;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Jobs;

/// <summary>
/// The module's scheduled job (hourly, its own Container Apps Job): orders still unconfirmed after
/// <c>Orders:ExpireUnpaidAfter</c> are cancelled. In the sample an order is paid when the Worker confirms it, so an
/// order left in Placed was never paid. Each cancellation is audited with the job as the actor.
/// </summary>
internal sealed partial class ExpireUnpaidOrdersJob(
    OrdersDbContext db, IOptions<OrdersOptions> options, TimeProvider clock, ILogger<ExpireUnpaidOrdersJob> logger) : IJob
{
    public const string Name = "orders-expire-unpaid";

    private const int BatchSize = 100;

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - options.Value.ExpireUnpaidAfter;
        var reason = $"Not paid within {options.Value.ExpireUnpaidAfter}.";
        var expired = 0;
        while (true)
        {
            var orders = await db.Orders
                .Where(order => order.Status == OrderStatus.Placed && order.PlacedAt < cutoff)
                .OrderBy(order => order.PlacedAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            foreach (var order in orders)
            {
                if (order.Cancel(reason, now) is OrderCancelled)
                {
                    expired++;
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
            if (orders.Count < BatchSize)
            {
                break;
            }
        }

        LogExpired(logger, expired);
        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Expired {Count} unpaid order(s).")]
    private static partial void LogExpired(ILogger logger, int count);
}
