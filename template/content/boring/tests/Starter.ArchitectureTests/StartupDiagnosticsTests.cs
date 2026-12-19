using Starter.Testing;

namespace Starter.ArchitectureTests;

[TestClass]
public sealed class StartupDiagnosticsTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task RunAsync_FirstAttemptFails_DisposesBeforeRetryAndTransfersOwnershipOnSuccess()
    {
        var fixture = new Fixture();
        var app = await fixture.RunAsync(TestContext.CancellationToken);

        Assert.AreEqual("build start describe dispose build start", string.Join(" ", fixture.Events));
        Assert.AreNotEqual(fixture.Tokens[0], fixture.Tokens[1]);
        Assert.AreSame(fixture.Apps[1], app);
        await app.DisposeAsync();
    }

    [TestMethod]
    public async Task RunAsync_BuildFails_PropagatesWithoutRetry()
    {
        var fixture = new Fixture { BuildError = new InvalidOperationException("build") };
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.BuildError, error);
        Assert.AreEqual("build", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_BuildFailsAfterAddingAResource_DisposesItAndPropagates()
    {
        var fixture = new Fixture { BuildError = new InvalidOperationException("build") };
        fixture.Resources.Add(new App(fixture.Events, null));
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.BuildError, error);
        Assert.AreEqual("build dispose", string.Join(" ", fixture.Events));
        Assert.IsEmpty(fixture.Resources);
    }

    [TestMethod]
    public async Task StartAsync_ReadOnlyAttemptResources_ThrowsBeforeBuilding()
    {
        var built = false;
        var error = await Assert.ThrowsExactlyAsync<ArgumentException>(() => StartupDiagnostics.StartAsync<int>("Probe", TimeSpan.FromMinutes(1),
            _ =>
            {
                built = true;
                throw new InvalidOperationException("build");
            },
            (_, _) => Task.FromResult(0), TestContext.CancellationToken, Array.Empty<IAsyncDisposable>()));

        Assert.AreEqual("attemptResources", error.ParamName);
        Assert.IsFalse(built);
    }

    [TestMethod]
    public async Task RunAsync_SecondBuildFails_ReportsBothAttemptsAndKeepsTheBuildError()
    {
        var fixture = new Fixture { SecondBuildError = new InvalidOperationException("rebuild") };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.SecondBuildError, failure.InnerException);
        StringAssert.Contains(failure.Message, "Attempt 1: InvalidOperationException: first");
        StringAssert.Contains(failure.Message, "Attempt 2 build: InvalidOperationException: rebuild");
        StringAssert.Contains(failure.Message, "resource log");
        Assert.AreEqual("build start describe dispose build", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_BothAttemptsFail_ReportsBothBeforeLogsAndKeepsLastError()
    {
        var fixture = new Fixture { SecondError = new InvalidOperationException("second") };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.SecondError, failure.InnerException);
        StringAssert.Contains(failure.Message, "Attempt 1: InvalidOperationException: first");
        StringAssert.Contains(failure.Message, "Attempt 2: InvalidOperationException: second");
        StringAssert.Contains(failure.Message, "resource log");
        Assert.IsLessThan(failure.Message.IndexOf("resource log", StringComparison.Ordinal),
            failure.Message.IndexOf("second", StringComparison.Ordinal));
        Assert.AreEqual("build start describe dispose build start describe dispose", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_DiagnosticsFail_StillDisposesAndRetries()
    {
        var fixture = new Fixture { DescribeError = new InvalidOperationException("report"), SecondError = new InvalidOperationException("second") };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.SecondError, failure.InnerException);
        StringAssert.Contains(failure.Message, "Diagnostics: InvalidOperationException: report");
        Assert.HasCount(2, fixture.Apps);
        Assert.AreEqual(2, fixture.Events.Count(e => e == "dispose"));
    }

    [TestMethod]
    public async Task RunAsync_DisposalFails_StopsRetryAndKeepsStartupError()
    {
        var fixture = new Fixture { DisposeError = new InvalidOperationException("cleanup") };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.FirstError, failure.InnerException);
        StringAssert.Contains(failure.Message, "Disposal:");
        StringAssert.Contains(failure.Message, "cleanup");
        Assert.AreEqual("build start describe dispose", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_StubCleanupFails_KeepsStartupErrorAndDoesNotRebuild()
    {
        var fixture = new Fixture();
        fixture.Resources.Add(new App(fixture.Events, new InvalidOperationException("stub cleanup")));
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.AreSame(fixture.FirstError, failure.InnerException);
        StringAssert.Contains(failure.Message, "stub cleanup");
        Assert.AreEqual("build start describe dispose dispose", string.Join(" ", fixture.Events));
        Assert.IsEmpty(fixture.Resources);
    }

    [TestMethod]
    public async Task RunAsync_CallerCancels_DisposesWithoutDiagnosticsOrRetry()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var fixture = new Fixture { OnStart = caller.Cancel };
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.RunAsync(caller.Token));

        Assert.AreEqual(caller.Token, error.CancellationToken);
        Assert.AreEqual("build start dispose", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_CancelledDuringDiagnostics_DisposesAndKeepsStartupError()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var fixture = new Fixture { OnDescribe = caller.Cancel };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(caller.Token));

        Assert.AreSame(fixture.FirstError, failure.InnerException);
        Assert.AreEqual("build start describe dispose", string.Join(" ", fixture.Events));
    }

    [TestMethod]
    public async Task RunAsync_AttemptTimesOut_RetriesWithAFreshToken()
    {
        var fixture = new Fixture { WaitForTimeout = true };
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() => fixture.RunAsync(TestContext.CancellationToken));

        Assert.IsInstanceOfType<OperationCanceledException>(failure.InnerException);
        Assert.HasCount(2, fixture.Tokens);
        Assert.AreNotEqual(fixture.Tokens[0], fixture.Tokens[1]);
        Assert.AreEqual(2, fixture.Events.Count(e => e == "dispose"));
    }

    [TestMethod]
    public async Task DisposeAllAsync_MultipleFailures_TriesEveryStubOnceAndPreservesStartupError()
    {
        List<string> events = [];
        List<IAsyncDisposable> stubs =
        [
            new App(events, new InvalidOperationException("labels")),
            new App(events, new InvalidOperationException("rates")),
            new App(events, null),
        ];
        var error = new InvalidOperationException("start");
        var failure = await Assert.ThrowsExactlyAsync<StartupFailedException>(() =>
            StartupDiagnostics.DisposeAllAsync(stubs, new StartupFailedException("startup failed", error)));

        Assert.AreSame(error, failure.InnerException);
        StringAssert.Contains(failure.Message, "labels");
        StringAssert.Contains(failure.Message, "rates");
        Assert.IsEmpty(stubs);
        await StartupDiagnostics.DisposeAllAsync(stubs);
        Assert.HasCount(3, events);
    }

    private sealed class Fixture
    {
        public List<IAsyncDisposable> Resources { get; } = [];
        public List<string> Events { get; } = [];
        public List<App> Apps { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public Exception FirstError { get; } = new InvalidOperationException("first");
        public Exception? SecondError { get; init; }
        public Exception? BuildError { get; init; }
        public Exception? SecondBuildError { get; init; }
        public Exception? DescribeError { get; init; }
        public Exception? DisposeError { get; init; }
        public Action? OnStart { get; init; }
        public Action? OnDescribe { get; init; }
        public bool WaitForTimeout { get; init; }

        public Task<App> RunAsync(CancellationToken ct) =>
            StartupDiagnostics.RunAsync("Probe", WaitForTimeout ? TimeSpan.Zero : TimeSpan.FromMinutes(1),
                BuildAsync, StartAsync, DescribeAsync, Resources, ct);

        private Task<App> BuildAsync(CancellationToken ct)
        {
            Events.Add("build");
            if ((Apps.Count == 0 ? BuildError : SecondBuildError) is { } error)
            {
                throw error;
            }

            Tokens.Add(ct);
            var app = new App(Events, DisposeError);
            Apps.Add(app);
            return Task.FromResult(app);
        }

        private async Task<App> StartAsync(App app, CancellationToken ct)
        {
            Events.Add("start");
            OnStart?.Invoke();
            if (WaitForTimeout)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }

            ct.ThrowIfCancellationRequested();
            if ((Apps.Count == 1 ? FirstError : SecondError) is { } error)
            {
                throw error;
            }

            return app;
        }

        private Task<string> DescribeAsync(App app)
        {
            Events.Add("describe");
            OnDescribe?.Invoke();
            return DescribeError is null ? Task.FromResult("resource log") : throw DescribeError;
        }
    }

    private sealed class App(List<string> events, Exception? error) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            events.Add("dispose");
            return error is null ? ValueTask.CompletedTask : ValueTask.FromException(error);
        }
    }
}
