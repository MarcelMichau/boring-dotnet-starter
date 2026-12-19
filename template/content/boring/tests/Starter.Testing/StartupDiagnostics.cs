using System.Text;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

namespace Starter.Testing;

public static class StartupDiagnostics
{
    private const int LinesPerResource = 40;

    public static Task<T> StartAsync<T>(
        string what, TimeSpan attemptTimeout,
        Func<CancellationToken, Task<DistributedApplication>> build,
        Func<DistributedApplication, CancellationToken, Task<T>> ready,
        CancellationToken cancellationToken, ICollection<IAsyncDisposable>? attemptResources = null)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(ready);
        if (attemptResources is { IsReadOnly: true })
        {
            throw new ArgumentException("Pass a collection that build can add to and a failed attempt can clear.", nameof(attemptResources));
        }

        return RunAsync(what, attemptTimeout, build, async (app, ct) =>
        {
            await app.StartAsync(ct);
            return await ready(app, ct);
        }, DescribeAsync, attemptResources ?? [], cancellationToken);
    }

    internal static async Task<T> RunAsync<TApp, T>(
        string what, TimeSpan attemptTimeout, Func<CancellationToken, Task<TApp>> build,
        Func<TApp, CancellationToken, Task<T>> start, Func<TApp, Task<string>> describe,
        ICollection<IAsyncDisposable> attemptResources, CancellationToken cancellationToken) where TApp : IAsyncDisposable
    {
        var summary = new StringBuilder($"{what} didn't start.");
        var logs = new StringBuilder();
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(attemptTimeout);
            TApp app;
            try
            {
                app = await build(timeout.Token);
            }
            catch (Exception error)
            {
                if (attempt == 1 || cancellationToken.IsCancellationRequested)
                {
                    await DisposeAllAsync(attemptResources, error);
                    throw;
                }

                AppendError(summary, $"Attempt {attempt} build", error);
                var failure = new StartupFailedException(summary.Append(logs).ToString(), error);
                await DisposeAllAsync(attemptResources, failure);
                throw failure;
            }

            try
            {
                var result = await start(app, timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception error)
            {
                var cancelled = cancellationToken.IsCancellationRequested;
                AppendError(summary, $"Attempt {attempt}", error);
                if (!cancelled)
                {
                    try
                    {
                        var report = await describe(app);
                        logs.AppendLine().Append("Attempt ").Append(attempt).Append(" resources").Append(report);
                    }
                    catch (Exception diagnosticError)
                    {
                        AppendError(summary, "Diagnostics", diagnosticError);
                    }
                }

                var disposed = false;
                List<IAsyncDisposable> owned = [app, .. attemptResources];
                try
                {
                    await DisposeAllAsync(owned);
                    disposed = true;
                }
                catch (Exception disposalError)
                {
                    AppendError(summary, "Disposal", disposalError);
                }
                finally
                {
                    attemptResources.Clear();
                }

                if (cancelled)
                {
                    throw new OperationCanceledException(summary.ToString(), error, cancellationToken);
                }

                if (attempt == 2 || !disposed || cancellationToken.IsCancellationRequested)
                {
                    throw new StartupFailedException(summary.Append(logs).ToString(), error);
                }

                Console.WriteLine($"{summary}{Environment.NewLine}Retrying once.{logs}");
            }
        }
    }

    internal static async Task DisposeAllAsync(ICollection<IAsyncDisposable> resources, Exception? primary = null)
    {
        List<Exception> failures = [];
        foreach (var resource in resources)
        {
            try
            {
                await resource.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        resources.Clear();
        if (failures.Count == 0)
        {
            return;
        }

        var cleanup = new AggregateException("Fixture cleanup failed.", failures);
        if (primary is null)
        {
            throw cleanup;
        }

        var message = $"{cleanup.Message}{Environment.NewLine}{primary.Message}";
        if (primary is OperationCanceledException cancelled)
        {
            throw new OperationCanceledException(message, primary, cancelled.CancellationToken);
        }

        throw new StartupFailedException(message, primary is StartupFailedException ? primary.InnerException! : primary);
    }

    private static void AppendError(StringBuilder summary, string stage, Exception error)
    {
        var message = error.Message.ReplaceLineEndings(" ");
        summary.AppendLine().Append(stage).Append(": ").Append(error.GetType().Name).Append(": ").Append(message);
    }

    private static async Task<string> DescribeAsync(DistributedApplication app)
    {
        var report = new StringBuilder();
        var logs = app.Services.GetRequiredService<ResourceLoggerService>();
        foreach (var resource in app.Services.GetRequiredService<DistributedApplicationModel>().Resources)
        {
            var state = app.ResourceNotifications.TryGetCurrentState(resource.Name, out var current)
                ? $"{current.Snapshot.State?.Text ?? "unknown"}{(current.Snapshot.HealthStatus is { } health ? $", {health}" : "")}"
                : "no state";
            report.AppendLine().Append("--- ").Append(resource.Name).Append(" (").Append(state).Append(')');
            foreach (var line in await TailAsync(logs, resource.Name))
            {
                report.AppendLine().Append("    ").Append(line);
            }
        }

        return report.ToString();
    }

    private static async Task<IReadOnlyList<string>> TailAsync(ResourceLoggerService logs, string resource)
    {
        var lines = new Queue<string>();
        using var window = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await foreach (var batch in logs.WatchAsync(resource).WithCancellation(window.Token))
            {
                foreach (var line in batch)
                {
                    lines.Enqueue(line.Content);
                    if (lines.Count > LinesPerResource)
                    {
                        lines.Dequeue();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }

        return [.. lines];
    }
}

public sealed class StartupFailedException(string message, Exception innerException) : Exception(message, innerException);
