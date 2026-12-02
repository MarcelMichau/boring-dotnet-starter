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

    /// <summary>Entra sign-in for Scalar (dev); wired by the AppHost from the app registration Bicep outputs.</summary>
    public ApiDocsOAuthOptions OAuth { get; set; } = new();
}

/// <summary>
/// Scalar's Entra authorization-code flow with PKCE (design-api-pipeline.md, "OpenAPI &amp; Scalar"). Empty locally and
/// in tests, where callers paste a bearer token instead.
/// </summary>
public sealed class ApiDocsOAuthOptions
{
    /// <summary>The docs client's application ID (a public SPA client, no secret).</summary>
    public string? ClientId { get; set; }

    /// <summary>The API's application ID URI, <c>api://&lt;name&gt;</c>; scopes are requested as <c>&lt;prefix&gt;/&lt;scope&gt;</c>.</summary>
    public string? ScopePrefix { get; set; }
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
