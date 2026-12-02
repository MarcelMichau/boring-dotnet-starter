using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrderAudit;

internal union GetOrderAuditResult(AuditPage, NotFoundError);

/// <summary>The order's audit trail, newest first, cursor-paginated (design-audit.md).</summary>
internal sealed class GetOrderAuditHandler(OrdersDbContext db)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    public async Task<GetOrderAuditResult> HandleAsync(Guid orderId, int limit, AuditCursor? after, CancellationToken cancellationToken)
    {
        var entityId = orderId.ToString();
        var query = db.AuditEntries.AsNoTracking().Where(entry => entry.EntityType == nameof(Order) && entry.EntityId == entityId);
        if (after is not null)
        {
            // Guid v7 doesn't sort chronologically in SQL Server's uniqueidentifier order, so page on (OccurredAt, Id).
            query = query.Where(entry => entry.OccurredAt < after.OccurredAt || (entry.OccurredAt == after.OccurredAt && entry.Id.CompareTo(after.Id) < 0));
        }

        var entries = await query.OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        if (entries.Count == 0 && after is null && !await db.Orders.AnyAsync(order => order.Id == new OrderId(orderId), cancellationToken))
        {
            return new NotFoundError("order", entityId);
        }

        var page = entries.Take(limit).ToList();
        var next = entries.Count > limit ? new AuditCursor(page[^1].OccurredAt, page[^1].Id).Encode() : null;
        return new AuditPage(
            [.. page.Select(entry => new AuditEntryResponse(
                entry.Id, entry.OccurredAt, entry.Action, entry.ActorId, entry.ActorType, entry.ClientAppId, entry.OnBehalfOfId,
                JsonElement.Parse(entry.Changes), entry.Reason, entry.TraceId))],
            next);
    }
}

/// <summary>The position after the last entry of a page: opaque to clients.</summary>
internal sealed record AuditCursor(DateTimeOffset OccurredAt, Guid Id)
{
    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{OccurredAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}|{Id}"));

    public static bool TryDecode(string value, out AuditCursor? cursor)
    {
        cursor = null;
        try
        {
            var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(value)).Split('|');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && Guid.TryParse(parts[1], out var id))
            {
                cursor = new AuditCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
            }
        }
        catch (FormatException)
        {
        }

        return cursor is not null;
    }
}
