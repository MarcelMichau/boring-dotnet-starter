using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Starter.Testing;

/// <summary>
/// Rule 18 at run time (design-observability.md, "Cost controls"): records every measurement on a <c>Starter.*</c> meter
/// while a test assembly runs, and <see cref="Violations"/> lists instruments not named <c>starter.*</c> and tags
/// outside the allow-list. Metric dimensions stay low-cardinality: never IDs (including <c>oid</c>).
/// Start it in <c>[AssemblyInitialize]</c> and check it in <c>[AssemblyCleanup]</c>.
/// </summary>
public sealed class MetricTagRecorder : IDisposable
{
    /// <summary>The tags a <c>Starter.*</c> metric may carry. Add a tag here only if its values are a small, fixed set.</summary>
    public static readonly IReadOnlySet<string> AllowedTags = new HashSet<string>(StringComparer.Ordinal)
    {
        "module",        // a module's name
        "subject",       // an integration event's subject
        "outcome",       // handled, duplicate, retry, poison
        "options.type",  // a runtime options class
    };

    private readonly MeterListener _listener = new();
    private readonly ConcurrentDictionary<string, byte> _violations = new(StringComparer.Ordinal);

    public MetricTagRecorder()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name.StartsWith("Starter.", StringComparison.Ordinal))
            {
                if (!instrument.Name.StartsWith("starter.", StringComparison.Ordinal))
                {
                    _violations.TryAdd($"{instrument.Meter.Name}: instrument '{instrument.Name}' is not named starter.*", 0);
                }

                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>(Record);
        _listener.SetMeasurementEventCallback<int>(Record);
        _listener.SetMeasurementEventCallback<double>(Record);
        _listener.Start();
    }

    /// <summary>Instruments and tags that break rule 18; empty when the assembly's runs kept to it.</summary>
    public IReadOnlyList<string> Violations
    {
        get
        {
            _listener.RecordObservableInstruments();
            return [.. _violations.Keys.Order(StringComparer.Ordinal)];
        }
    }

    private void Record<T>(Instrument instrument, T measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
    {
        foreach (var tag in tags)
        {
            if (!AllowedTags.Contains(tag.Key))
            {
                _violations.TryAdd($"{instrument.Name}: tag '{tag.Key}' is not in the allow-list", 0);
            }
        }
    }

    public void Dispose() => _listener.Dispose();
}
