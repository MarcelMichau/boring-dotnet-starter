using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.AzureAppConfiguration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.FeatureManagement;
using Microsoft.FeatureManagement.FeatureFilters;
using Microsoft.Identity.Web;

namespace Starter.Modularity.Features;

/// <summary>
/// Lifecycle metadata every feature-flag constant carries (design-configuration.md). An architecture test fails the
/// build when a flag lacks it or when <see cref="RemoveBy"/> has passed. Gap filled: the library has no flag lifecycle.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class FeatureFlagAttribute : Attribute
{
    /// <summary>The team that removes the flag.</summary>
    public string Owner { get; init; } = "";

    /// <summary>ISO date (<c>yyyy-MM-dd</c>) by which the code path and the flag are removed.</summary>
    public string RemoveBy { get; init; } = "";
}

/// <summary>Marks an endpoint gated by a feature flag. Read by OpenAPI and the tests.</summary>
public sealed record RequiredFeatureMetadata(string Feature);

/// <summary>
/// Feature flags on Microsoft.FeatureManagement's documented capabilities: the Microsoft Feature Management schema
/// (<c>feature_management:feature_flags</c>), built-in filters, snapshot evaluation per request, a missing flag is off,
/// and a flag referencing an unregistered filter throws (<c>IgnoreMissingFeatureFilters</c> stays off).
/// </summary>
public static class FeatureFlags
{
    /// <summary>The connection name the AppHost wires in Azure (<c>ConnectionStrings__config</c>).</summary>
    public const string ConnectionName = "config";

    /// <summary>How often flags refresh from App Configuration (the library's default).</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A key no one writes. App Configuration holds feature flags only; selecting this keeps the provider from loading
    /// every unlabelled key-value, which it does by default. Gap filled: the provider has no "flags only" switch.
    /// </summary>
    internal const string NoKeyValues = "__feature-flags-only__";

    /// <summary>
    /// The Worker's registration. The built-in <c>ContextualTargetingFilter</c> serves Microsoft.Targeting when code passes
    /// a <c>TargetingContext</c> (e.g. built from a message's <c>initiated-by</c>); otherwise flags evaluate without one.
    /// In Azure, flags come from App Configuration and a background loop refreshes them (no requests drive it here).
    /// </summary>
    public static IHostApplicationBuilder AddFeatureFlags(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddFeatureManagement();
        if (builder.AddAppConfigurationFlags())
        {
            builder.Services.AddHostedService<FeatureFlagRefresher>();
        }

        return builder;
    }

    /// <summary>
    /// The API's registration: <c>TargetingFilter</c> with the caller's Entra identity (called by AddApiPlatform). In
    /// Azure, flags come from App Configuration and requests trigger refresh (<see cref="UseFeatureFlagRefresh"/>).
    /// </summary>
    internal static IHostApplicationBuilder AddApiFeatureFlags(this IHostApplicationBuilder builder)
    {
        builder.Services.AddFeatureManagement().WithTargeting<EntraTargetingContextAccessor>();
        builder.AddAppConfigurationFlags();
        return builder;
    }

    /// <summary>Request-driven flag refresh from App Configuration; nothing when flags come from appsettings (local, tests).</summary>
    public static IApplicationBuilder UseFeatureFlagRefresh(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.ApplicationServices.GetService<IConfigurationRefresherProvider>() is null ? app : app.UseAzureAppConfiguration();
    }

    /// <summary>
    /// Azure App Configuration as a source of feature flags only (Microsoft Feature Management schema), through Aspire's
    /// client integration with the app's managed identity. Dev and prod only: locally and in tests flags come from
    /// the <c>feature_management</c> section in appsettings. Returns whether it was added.
    /// </summary>
    private static bool AddAppConfigurationFlags(this IHostApplicationBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(ConnectionName)))
        {
            return false;
        }

        builder.AddAzureAppConfiguration(ConnectionName, configureOptions: options => options
            .Select(NoKeyValues)
            .UseFeatureFlags(flags => flags.SetRefreshInterval(RefreshInterval)));
        builder.Services.AddAzureAppConfiguration();
        return true;
    }

    /// <summary>
    /// Gates an endpoint on a flag: 404 when off, like the library's default disabled-feature handler for MVC.
    /// Gap filled: the library documents no minimal API gate. Evaluates through the request's snapshot.
    /// </summary>
    public static TBuilder RequireFeature<TBuilder>(this TBuilder builder, string feature) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feature);

        builder.WithMetadata(new RequiredFeatureMetadata(feature));
        builder.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status404NotFound, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), ["application/problem+json"]));
        builder.AddEndpointFilter(async (context, next) =>
        {
            var features = context.HttpContext.RequestServices.GetRequiredService<IVariantFeatureManagerSnapshot>();
            return await features.IsEnabledAsync(feature, context.HttpContext.RequestAborted)
                ? await next(context)
                : TypedResults.NotFound();   // bare 404; UseStatusCodePages turns it into ProblemDetails
        });
        return builder;
    }
}

/// <summary>
/// Targets on the Entra identity, not display names: <c>UserId</c> = <c>oid</c> (users and services), <c>Groups</c> =
/// <c>groups</c> (security groups) + <c>roles</c> (app roles, so a flag can target a calling service).
/// Gap filled through the library's <c>WithTargeting&lt;T&gt;()</c> extension point; its default accessor uses
/// <c>Identity.Name</c> and role claims.
/// </summary>
internal sealed class EntraTargetingContextAccessor(IHttpContextAccessor httpContextAccessor) : ITargetingContextAccessor
{
    public ValueTask<TargetingContext> GetContextAsync()
    {
        var user = httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();
        var groups = user.FindAll("groups")
            .Concat(user.FindAll(ClaimConstants.Roles))
            .Concat(user.FindAll(ClaimConstants.Role))
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return ValueTask.FromResult(new TargetingContext { UserId = user.GetObjectId(), Groups = groups });
    }
}

/// <summary>
/// Refreshes App Configuration flags in hosts without requests (the Worker). Gap filled: the library's refresh is
/// triggered by middleware or explicit <c>TryRefreshAsync</c> calls (design-configuration.md, "Refresh").
/// </summary>
internal sealed partial class FeatureFlagRefresher(IConfigurationRefresherProvider refreshers, TimeProvider clock, ILogger<FeatureFlagRefresher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FeatureFlags.RefreshInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var refresher in refreshers.Refreshers)
            {
                if (!await refresher.TryRefreshAsync(stoppingToken))
                {
                    LogRefreshFailed(logger, refresher.AppConfigurationEndpoint);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing feature flags from {Endpoint} failed; keeping the last values.")]
    private static partial void LogRefreshFailed(ILogger logger, Uri? endpoint);
}
