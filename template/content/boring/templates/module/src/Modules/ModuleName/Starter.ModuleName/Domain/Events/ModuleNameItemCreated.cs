using Starter.SharedKernel;

namespace Starter.ModuleName.Domain.Events;

internal sealed record ModuleNameItemCreated(ModuleNameItemId ItemId, DateTimeOffset CreatedAt) : IDomainEvent
{
    public string AuditAction => "modulename.item.created";
}
