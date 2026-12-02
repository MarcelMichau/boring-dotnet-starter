using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Starter.Modularity;

/// <summary>Static API settings, bound to <c>Api</c> and validated on start (design-configuration.md).</summary>
public sealed class ApiOptions
{
    public const string SectionName = "Api";

    public ApiDocsOptions Docs { get; set; } = new();

    [ValidateObjectMembers]
    public ApiRateLimitOptions RateLimiting { get; set; } = new();

    /// <summary>Default request timeout (504 when exceeded); endpoints can override it.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class ApiDocsOptions
{
    /// <summary>Maps <c>/openapi/{version}.json</c> and <c>/scalar/</c>. On locally and in dev, off in prod.</summary>
    public bool Enabled { get; set; }
}

/// <summary>Token bucket per caller (<c>oid</c>), in memory per replica: an abuse guard, not a quota.</summary>
public sealed class ApiRateLimitOptions
{
    [Range(1, 1_000_000)]
    public int TokenLimit { get; set; } = 100;

    [Range(1, 1_000_000)]
    public int TokensPerPeriod { get; set; } = 100;

    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan ReplenishmentPeriod { get; set; } = TimeSpan.FromSeconds(10);
}

[OptionsValidator]
internal sealed partial class ApiOptionsValidator : IValidateOptions<ApiOptions>;
