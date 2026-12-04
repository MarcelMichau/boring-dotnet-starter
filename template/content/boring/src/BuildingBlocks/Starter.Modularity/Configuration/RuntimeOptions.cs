using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Starter.Modularity.Configuration;

/// <summary>
/// A runtime setting's current value (design-configuration.md, "Runtime settings"): the same shape as
/// <c>IOptionsMonitor&lt;T&gt;.CurrentValue</c>, but an invalid edit in App Configuration is rejected and the last valid
/// value stays. Read <see cref="CurrentValue"/> once per operation, so one operation sees one value.
/// </summary>
public interface IRuntimeOptions<out TOptions> where TOptions : class
{
    TOptions CurrentValue { get; }
}

/// <summary>
/// Registers runtime settings: people-owned values under <c>Runtime:</c> that change without a deploy.
/// Gap filled: the options library validates on access and throws <c>OptionsValidationException</c> on every read after
/// a bad refresh; it has no keep-last-valid behaviour. Binding, the source-generated validator and App Configuration
/// refresh stay the libraries'.
/// </summary>
public static class RuntimeSettings
{
    /// <summary>The section every runtime setting lives under, in App Configuration and in local/test configuration.</summary>
    public const string SectionPrefix = "Runtime:";

    /// <summary>The meter holding <c>starter.runtime_settings.rejected</c>.</summary>
    public const string TelemetryName = "Starter.Configuration";

    /// <summary>
    /// Binds <typeparamref name="TOptions"/> (a <c>*RuntimeOptions</c> class) to <paramref name="section"/> under
    /// <c>Runtime:</c>, validated by <typeparamref name="TValidator"/> (<c>[OptionsValidator]</c>). An invalid value at
    /// startup fails the revision, like other options; an invalid value after a refresh is rejected and the last valid
    /// value stays. Code reads it through <see cref="IRuntimeOptions{TOptions}"/> only.
    /// </summary>
    /// <param name="bind">
    /// Always <c>static (section, options) => section.Bind(options)</c>. It is written at the call site, where the
    /// options type is concrete, so the configuration binding generator replaces it with generated code; it can't bind
    /// a generic type here (SYSLIB1104).
    /// </param>
    public static IHostApplicationBuilder AddRuntimeOptions<TOptions, TValidator>(
        this IHostApplicationBuilder builder, string section, Action<IConfiguration, TOptions> bind)
        where TOptions : class
        where TValidator : class, IValidateOptions<TOptions>
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        ArgumentNullException.ThrowIfNull(bind);
        if (!section.StartsWith(SectionPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Runtime settings live under '{SectionPrefix}'; '{section}' doesn't.", nameof(section));
        }

        // Bound without BindConfiguration on purpose: its change-token source would make IOptionsMonitor<TOptions>
        // re-validate inside the configuration reload callback and throw there. With no change-token source, the
        // monitor keeps the value ValidateOnStart validated, which becomes the first "last valid value".
        builder.Services.AddOptions<TOptions>()
            .Configure<IConfiguration>((options, configuration) => bind(configuration.GetSection(section), options))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        builder.Services.TryAddSingleton<RuntimeSettingsMetrics>();
        builder.Services.AddSingleton<IRuntimeOptions<TOptions>>(services => new RuntimeOptions<TOptions>(
            section,
            services.GetRequiredService<IConfiguration>(),
            services.GetRequiredService<IOptionsMonitor<TOptions>>(),
            services.GetRequiredService<IOptionsFactory<TOptions>>(),
            services.GetRequiredService<RuntimeSettingsMetrics>(),
            services.GetRequiredService<ILogger<RuntimeOptions<TOptions>>>()));

        // Created at startup, so it watches for reloads from the start rather than from its first read.
        builder.Services.AddHostedService(services => new RuntimeOptionsActivator<TOptions>(services.GetRequiredService<IRuntimeOptions<TOptions>>()));
        return builder;
    }
}

/// <summary>
/// Holds the last valid value and rebinds on every configuration reload (App Configuration refresh, or any other
/// source's reload). A valid value replaces the current one. An invalid one is rejected: a warning names the section
/// and the validation errors (never the values), and <c>starter.runtime_settings.rejected</c> counts it, which fires
/// alert #10. One configuration reload raises several change notifications (one per provider), and other sources reload
/// too, so the section is processed only when its own key-values changed: each edit is applied or rejected once.
/// </summary>
internal sealed partial class RuntimeOptions<TOptions> : IRuntimeOptions<TOptions>, IDisposable where TOptions : class
{
    private readonly string _section;
    private readonly IConfiguration _configuration;
    private readonly Lock _gate = new();
    private readonly IOptionsFactory<TOptions> _factory;
    private readonly RuntimeSettingsMetrics _metrics;
    private readonly ILogger _logger;
    private readonly IDisposable _subscription;
    private TOptions _current;
    private string? _processed;

    public RuntimeOptions(
        string section,
        IConfiguration configuration,
        IOptionsMonitor<TOptions> startupValue,
        IOptionsFactory<TOptions> factory,
        RuntimeSettingsMetrics metrics,
        ILogger logger)
    {
        _section = section;
        _configuration = configuration;
        _factory = factory;
        _metrics = metrics;
        _logger = logger;

        // The value validated at startup (the monitor caches it and nothing invalidates it), then whatever is newer.
        _current = startupValue.CurrentValue;
        Reload();
        _subscription = ChangeToken.OnChange(configuration.GetReloadToken, Reload);
    }

    public TOptions CurrentValue => Volatile.Read(ref _current);

    public void Dispose() => _subscription.Dispose();

    private void Reload()
    {
        var content = string.Join('\n', _configuration.GetSection(_section).AsEnumerable()
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value}"));
        lock (_gate)
        {
            if (content == _processed)
            {
                return;
            }

            _processed = content;
            Apply();
        }
    }

    private void Apply()
    {
        try
        {
            Volatile.Write(ref _current, _factory.Create(Options.DefaultName));
        }
        catch (OptionsValidationException exception)
        {
            Reject(exception.Failures);
        }
        catch (InvalidOperationException exception)
        {
            // The binder couldn't convert a value (e.g. text where a number belongs).
            Reject([exception.Message]);
        }
    }

    private void Reject(IEnumerable<string> failures)
    {
        _metrics.Rejected(typeof(TOptions).Name);
        LogRejected(_logger, _section, typeof(TOptions).Name, string.Join("; ", failures));
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Runtime setting {Section} rejected; {OptionsType} keeps its last valid value. Fix the value in App Configuration. Errors: {Errors}")]
    private static partial void LogRejected(ILogger logger, string section, string optionsType, string errors);
}

/// <summary>Resolves <see cref="IRuntimeOptions{TOptions}"/> when the host starts; does nothing else.</summary>
#pragma warning disable CS9113 // the parameter exists to be resolved
internal sealed class RuntimeOptionsActivator<TOptions>(IRuntimeOptions<TOptions> activated) : IHostedService where TOptions : class
#pragma warning restore CS9113
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary><c>starter.runtime_settings.rejected</c>, tagged with the options type (design-observability.md, alert #10).</summary>
internal sealed class RuntimeSettingsMetrics
{
    private readonly Counter<long> _rejected;

    public RuntimeSettingsMetrics(IMeterFactory meters)
    {
        _rejected = meters.Create(RuntimeSettings.TelemetryName)
            .CreateCounter<long>("starter.runtime_settings.rejected", description: "Runtime-setting values rejected by validation; the last valid value stays.");
    }

    public void Rejected(string optionsType) => _rejected.Add(1, new KeyValuePair<string, object?>("options.type", optionsType));
}
