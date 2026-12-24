using System.Buffers.Text;
using System.Text;
using Starter.Modularity.Audit;

namespace Starter.BuildingBlocks.Tests;

[TestClass]
public sealed class AuditCursorTests
{
    [TestMethod]
    public void TryDecode_EncodedCursor_RoundTrips()
    {
        var cursor = new AuditCursor(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), Guid.NewGuid());

        Assert.IsTrue(AuditCursor.TryDecode(cursor.Encode(), out var decoded));
        Assert.AreEqual(cursor, decoded);
    }

    [TestMethod]
    [DataRow("9223372036854775807")]
    [DataRow("-1")]
    [DataRow("now")]
    public void TryDecode_TicksOutsideTheDateRange_IsRejected(string ticks)
    {
        var value = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{ticks}|{Guid.NewGuid()}"));

        Assert.IsFalse(AuditCursor.TryDecode(value, out _));
    }
}
