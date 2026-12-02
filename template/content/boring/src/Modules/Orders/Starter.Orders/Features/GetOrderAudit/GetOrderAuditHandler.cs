using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Starter.Orders.Domain;
using Starter.Orders.Persistence;
using Starter.SharedKernel;

namespace Starter.Orders.Features.GetOrderAudit;

internal union GetOrderAuditResult(AuditPage, NotFoundError, RuleBrokenError);

/// <summary>The order's audit trail, newest first, cursor-paginated (design-audit.md).</summary>
internal sealed class GetOrderAuditHandler(OrdersDbContext db)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    public async Task<GetOrderAuditResult> HandleAsync(Guid orderId, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var size = limit ?? DefaultLimit;
        if (size is < 1 or > MaxLimit)
        {
            return new RuleBrokenError("pagination.invalid-limit", $"limit must be between 1 and {MaxLimit}.");
        }

        var entityId = orderId.ToString();
        var query = db.AuditEntries.AsNoTracking().Where(entry => entry.EntityType == nameof(Order) && entry.EntityId == entityId);
        if (cursor is not null)
        {
            if (Cursor.Decode(cursor) is not var (occurredAt, id))
            {
                return new RuleBrokenError("pagination.invalid-cursor", "The cursor is not one this API returned.");
            }

            // Guid v7 doesn't sort chronologically in SQL Server's uniqueidentifier order, so page on (OccurredAt, Id).
            query = query.Where(entry => entry.OccurredAt < occurredAt || (entry.OccurredAt == occurredAt && entry.Id.CompareTo(id) < 0));
        }

        var entries = await query.OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken);

        if (entries.Count == 0 && cursor is null && !await db.Orders.AnyAsync(order => order.Id == new OrderId(orderId), cancellationToken))
        {
            return new NotFoundError("order", entityId);
        }

        var page = entries.Take(size).ToList();
        var next = entries.Count > size ? Cursor.Encode(page[^1].OccurredAt, page[^1].Id) : null;
        return new AuditPage(
            [.. page.Select(entry => new AuditEntryResponse(
                entry.Id, entry.OccurredAt, entry.Action, entry.ActorId, entry.ActorType, entry.ClientAppId, entry.OnBehalfOfId,
                JsonElement.Parse(entry.Changes), entry.Reason, entry.TraceId))],
            next);
    }

    private static class Cursor
    {
        public static string Encode(DateTimeOffset occurredAt, Guid id) =>
            Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{occurredAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}|{id}"));

        public static (DateTimeOffset OccurredAt, Guid Id)? Decode(string cursor)
        {
            try
            {
                var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor)).Split('|');
                return parts.Length == 2
                       && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                       && Guid.TryParse(parts[1], out var id)
                    ? (new DateTimeOffset(ticks, TimeSpan.Zero), id)
                    : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
