using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Starter.Testing;

public sealed class MetricTagRecorder : IDisposable
{
    public static readonly IReadOnlySet<string> AllowedTags = new HashSet<string>(StringComparer.Ordinal)
    {
        "module",
        "subject",
        "outcome",
        "options.type",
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
