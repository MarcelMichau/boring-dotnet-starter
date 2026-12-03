using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Starter.AppHost;
using Starter.Testing;

[assembly: DoNotParallelize]   // system tests run serially against one running application

namespace Starter.SystemTests;

/// <summary>
/// The assembly fixture: the real AppHost with the Local profile (SQL Server, Service Bus emulator, Redis, migrations,
/// API, Worker), started once. Containers are throwaway (no data volumes), and the API trusts <see cref="TestTokens"/>.
/// </summary>
[TestClass]
public static class AppFixture
{
    private static DistributedApplication? s_app;

    public static DistributedApplication App => s_app ?? throw new InvalidOperationException("The assembly fixture didn't start.");

    [AssemblyInitialize]
    public static async Task StartAsync(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));   // first run pulls SQL Server, the emulator and Redis

        var builder = await DistributedApplicationTestingBuilder.CreateAsync<ApplicationHost>(timeout.Token);
        foreach (var container in builder.Resources.OfType<ContainerResource>())
        {
            // Fresh state per run, and no clash with a developer's local data volumes.
            foreach (var mount in container.Annotations.OfType<ContainerMountAnnotation>().ToList())
            {
                container.Annotations.Remove(mount);
            }
        }

        var api = builder.Resources.OfType<IResourceWithEnvironment>().Single(resource => resource.Name == "api");
        builder.CreateResourceBuilder(api).WithEnvironment(environment =>
        {
            foreach (var (key, value) in TestTokens.ApiSettings)
            {
                environment.EnvironmentVariables[key.Replace(":", "__", StringComparison.Ordinal)] = value ?? "";
            }
        });

        //#if (sampleModule)
        // dlq-replay's arguments, which Container Apps passes at start (runbooks.md); locally its settings.
        var replay = builder.Resources.OfType<IResourceWithEnvironment>().Single(resource => resource.Name == "dlq-replay");
        builder.CreateResourceBuilder(replay).WithEnvironment("DeadLetterReplay__Subscription", "orders/orders");

        //#endif
        s_app = await builder.BuildAsync(timeout.Token);
        try
        {
            await s_app.StartAsync(timeout.Token);
            await s_app.ResourceNotifications.WaitForResourceHealthyAsync("api", timeout.Token);
            await s_app.ResourceNotifications.WaitForResourceAsync("worker", KnownResourceStates.Running, timeout.Token);
        }
        catch
        {
            await StopAsync();
            throw;
        }
    }

    [AssemblyCleanup]
    public static async Task StopAsync()
    {
        if (s_app is not null)
        {
            await s_app.DisposeAsync();
            s_app = null;
        }
    }

    /// <summary>Starts a job resource (explicit start locally) and returns its exit code.</summary>
    public static async Task<int?> RunJobAsync(string job, CancellationToken cancellationToken)
    {
        var started = await App.ResourceCommands.ExecuteCommandAsync(job, KnownResourceCommands.StartCommand, cancellationToken);
        Assert.IsTrue(started.Success, started.Message);
        var finished = await App.ResourceNotifications.WaitForResourceAsync(
            job, e => KnownResourceStates.TerminalStates.Contains(e.Snapshot.State?.Text), cancellationToken);
        return finished.Snapshot.ExitCode;
    }

    /// <summary>An API client calling as a user with the given scopes.</summary>
    public static HttpClient UserClient(string objectId, params string[] scopes)
    {
        var client = App.CreateHttpClient("api");
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.ForUser(objectId, scopes));
        return client;
    }

    /// <summary>Polls until <paramref name="condition"/> holds; Aspire tests never use fixed sleeps.</summary>
    public static async Task EventuallyAsync(Func<Task<bool>> condition, string what, CancellationToken cancellationToken, TimeSpan? within = null)
    {
        ArgumentNullException.ThrowIfNull(condition);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(within ?? TimeSpan.FromSeconds(60));
        try
        {
            while (!await condition())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Assert.Fail($"Timed out waiting for {what}.");
        }
    }
}
