using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class FirstOrdersTests
{
    [TestMethod]
    public Task Post_NewOrder_RoundTripsThroughSql() => SqlFixture.RoundTripAsync();
}

[TestClass]
public sealed class SecondOrdersTests
{
    [TestMethod]
    public Task Post_NewOrder_RoundTripsThroughSql() => SqlFixture.RoundTripAsync();
}
