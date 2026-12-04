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

    /// <summary>
    /// The built (not started) host. The AppHost's shared settings for <paramref name="environment"/>, then
    /// <paramref name="settings"/>, become command-line configuration after any leading <paramref name="arguments"/>
    /// (e.g. the Worker's <c>job smoke-test</c>); later values win. Dispose the host afterwards.
    /// </summary>
    public static IHost Build(
        Assembly entryAssembly, IReadOnlyDictionary<string, string?> settings, string environment = ApiFactory.TestingEnvironment, IReadOnlyList<string>? arguments = null)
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

        // The host's own project folder is the content root, as WebApplicationFactory does for web hosts: every host's
        // appsettings*.json is copied to the test output folder, and there only one of each name survives.
        string[] args =
        [
            .. arguments ?? [], $"--environment={environment}", $"--contentRoot={ProjectDirectory(entryAssembly)}",
            .. AppHostSettings.SharedFor(environment).Select(setting => $"--{setting.Key}={setting.Value}"),
            .. settings.Select(setting => $"--{setting.Key}={setting.Value}"),
        ];
        try
        {
            entryPoint.Invoke(null, [args]);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is HostCapturedException)
        {
        }

        return captured ?? throw new InvalidOperationException($"{entryAssembly.GetName().Name} never built a host.");
    }

    /// <summary>The folder of the project that builds <paramref name="assembly"/>, found under the folder holding the .slnx.</summary>
    private static string ProjectDirectory(Assembly assembly)
    {
        var name = assembly.GetName().Name;
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.EnumerateFiles("*.slnx").Any())
            {
                return directory.EnumerateFiles($"{name}.csproj", SearchOption.AllDirectories).Single().DirectoryName!;
            }
        }

        throw new InvalidOperationException($"No .slnx found above {AppContext.BaseDirectory}.");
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
