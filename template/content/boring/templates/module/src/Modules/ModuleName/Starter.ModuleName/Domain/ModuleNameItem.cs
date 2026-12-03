using Starter.ModuleName.Domain.Events;
using Starter.SharedKernel;

namespace Starter.ModuleName.Domain;

/// <summary>
/// The example aggregate root (<c>--with-example</c>): a named item. Invariants live here; behaviour that can fail returns
/// a union (design-solution-layout.md). Audited by default (<see cref="AggregateRoot"/>), with the business verb from
/// its domain event.
/// </summary>
internal sealed class ModuleNameItem : AggregateRoot
{
    private ModuleNameItem(ModuleNameItemId id, string name, DateTimeOffset createdAt)
    {
        Id = id;
        Name = name;
        CreatedAt = createdAt;
    }

    public ModuleNameItemId Id { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static ModuleNameItem Create(string name, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var item = new ModuleNameItem(ModuleNameItemId.New(), name.Trim(), now);
        item.Raise(new ModuleNameItemCreated(item.Id, now));
        return item;
    }
}
