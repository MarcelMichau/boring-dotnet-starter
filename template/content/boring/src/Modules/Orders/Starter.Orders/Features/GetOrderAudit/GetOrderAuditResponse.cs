using System.Text.Json;

namespace Starter.Orders.Features.GetOrderAudit;

internal sealed record AuditPage(IReadOnlyList<AuditEntryResponse> Items, string? NextCursor);

internal sealed record AuditEntryResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string ActorId,
    string ActorType,
    string? ClientAppId,
    string? OnBehalfOfId,
    JsonElement Changes,
    string? Reason,
    string? TraceId);
