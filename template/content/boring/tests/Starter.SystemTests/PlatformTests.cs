using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace Starter.SystemTests;

/// <summary>The application comes up as a whole: migrations complete, the API is ready and the Worker runs.</summary>
[TestClass]
public sealed class PlatformTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task Application_Started_MigrationsSucceededAndTheApiIsReady()
    {
        var migrations = await AppFixture.App.ResourceNotifications.WaitForResourceAsync(
            "migrations", e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text), TestContext.CancellationToken);
        Assert.AreEqual(0, migrations.Snapshot.ExitCode);

        using var client = AppFixture.App.CreateHttpClient("api");
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, ready.StatusCode);
    }

    /// <summary>The Worker image's <c>job smoke-test</c> mode passes against the running API (design-environments.md).</summary>
    [TestMethod]
    public async Task SmokeTest_Started_ExitsWithSuccess()
    {
        var result = await AppFixture.App.ResourceCommands.ExecuteCommandAsync("smoke-test", KnownResourceCommands.StartCommand, TestContext.CancellationToken);
        Assert.IsTrue(result.Success, result.Message);

        var smokeTest = await AppFixture.App.ResourceNotifications.WaitForResourceAsync(
            "smoke-test", e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text), TestContext.CancellationToken);
        Assert.AreEqual(0, smokeTest.Snapshot.ExitCode);
    }

    /// <summary>A scheduled job's logic runs when its resource is started (design-testing.md, layer 3).</summary>
    [TestMethod]
    [DataRow("housekeeping")]
    [DataRow("audit-retention")]
    public async Task ScheduledJob_Started_ExitsWithSuccess(string job)
    {
        Assert.AreEqual(0, await AppFixture.RunJobAsync(job, TestContext.CancellationToken));
    }
}
