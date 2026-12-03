using Microsoft.Extensions.Time.Testing;
using Starter.ModuleName.Domain;
using Starter.ModuleName.Domain.Events;

namespace Starter.ModuleName.Tests;

[TestClass]
public sealed class ModuleNameItemTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(s_now);

    [TestMethod]
    public void Create_Name_IsTrimmedAndRaisesItemCreated()
    {
        var item = ModuleNameItem.Create("  First  ", _clock.GetUtcNow());

        Assert.AreEqual("First", item.Name);
        Assert.AreEqual(s_now, item.CreatedAt);
        var created = (ModuleNameItemCreated)item.DomainEvents.Single();
        Assert.AreEqual(item.Id, created.ItemId);
        Assert.AreEqual("modulename.item.created", created.AuditAction);
    }
}
