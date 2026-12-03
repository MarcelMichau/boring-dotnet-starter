using Microsoft.EntityFrameworkCore;
using Starter.Modularity.Audit;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrderAudit;

internal union GetOrderAuditResult(AuditPage, NotFoundError);

/// <summary>The order's audit trail, newest first, cursor-paginated (design-audit.md).</summary>
internal sealed class GetOrderAuditHandler(OrdersDbContext db)
{
    public async Task<GetOrderAuditResult> HandleAsync(Guid orderId, AuditPaging paging, CancellationToken cancellationToken)
    {
        var entityId = orderId.ToString();
        var page = await AuditTrail.ReadPageAsync(
            db.AuditEntries.Where(entry => entry.EntityType == nameof(Order) && entry.EntityId == entityId), paging, cancellationToken);

        if (page.Items.Count == 0 && paging.After is null && !await db.Orders.AnyAsync(order => order.Id == new OrderId(orderId), cancellationToken))
        {
            return new NotFoundError("order", entityId);
        }

        return page;
    }
}
