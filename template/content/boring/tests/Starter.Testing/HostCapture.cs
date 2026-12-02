using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Hosting;

namespace Starter.Testing;

/// <summary>
/// Builds a non-web host from its real <c>Program.cs</c> without running it, to inspect its services: runs the entry
/// point and stops it at <c>HostBuilt</c>, the hosting diagnostic event Microsoft's own tooling uses
/// (<c>WebApplicationFactory</c>, <c>dotnet ef</c>). Gap filled: WebApplicationFactory covers web hosts only.
/// </summary>
public static class HostCapture
{
    private const string HostingListener = "Microsoft.Extensions.Hosting";

    /// <summary>The built (not started) host. Settings become command-line configuration; dispose the host afterwards.</summary>
    public static IHost Build(Assembly entryAssembly, IReadOnlyDictionary<string, string?> settings, string environment = ApiFactory.TestingEnvironment)
    {
        ArgumentNullException.ThrowIfNull(entryAssembly);
        ArgumentNullException.ThrowIfNull(settings);
        var entryPoint = entryAssembly.EntryPoint ?? throw new InvalidOperationException($"{entryAssembly.GetName().Name} has no entry point.");

        IHost? captured = null;
        using var subscription = DiagnosticListener.AllListeners.Subscribe(new Observer<DiagnosticListener>(listener =>
        {
            if (listener.Name == HostingListener)
            {
                listener.Subscribe(new Observer<KeyValuePair<string, object?>>(e =>
                {
                    if (e.Key == "HostBuilt" && e.Value is IHost host && captured is null)
                    {
                        captured = host;
                        throw new HostCapturedException();
                    }
                }));
            }
        }));

        string[] args = [$"--environment={environment}", .. settings.Select(setting => $"--{setting.Key}={setting.Value}")];
        try
        {
            entryPoint.Invoke(null, [args]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is HostCapturedException)
        {
        }

        return captured ?? throw new InvalidOperationException($"{entryAssembly.GetName().Name} never built a host.");
    }

    private sealed class HostCapturedException : Exception;

    private sealed class Observer<T>(Action<T> onNext) : IObserver<T>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(T value) => onNext(value);
    }
}
