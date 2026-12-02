using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Common Aspire service defaults for every host: OpenTelemetry, health checks, resilience and service discovery.
/// Based on the Aspire 17 service defaults, with health endpoints mapped in every environment (design-api-pipeline.md).
/// </summary>
public static class Extensions
{
    public const string HealthLivePath = "/health/live";
    public const string HealthReadyPath = "/health/ready";
    private const string LiveTag = "live";

    /// <summary>Outbox, dispatch and inbox spans and the <c>starter.messaging.*</c> metrics (design-observability.md).</summary>
    private const string MessagingTelemetry = "Starter.Messaging";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddMeter(MessagingTelemetry)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation())
            .WithTracing(tracing => tracing
                .AddSource(builder.Environment.ApplicationName)
                .AddSource(MessagingTelemetry)
                .AddSource("Microsoft.FeatureManagement")   // flag evaluations (flags with "telemetry": { "enabled": true })
                .AddAspNetCoreInstrumentation(options =>
                    // Health probes are not traced (design-observability.md).
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation());

        // OTLP to the Aspire dashboard locally. The Azure Monitor OpenTelemetry Distro for Azure is added
        // in a later phase (design-observability.md).
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    /// <summary>
    /// Maps <c>/health/live</c> (process only) and <c>/health/ready</c> (all checks). Anonymous, no details,
    /// in every environment, because Container Apps probes and the smoke-test job use them.
    /// </summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(HealthLivePath, new HealthCheckOptions { Predicate = check => check.Tags.Contains(LiveTag) })
            .AllowAnonymous()
            .Add(WithoutTelemetry);
        endpoints.MapHealthChecks(HealthReadyPath)
            .AllowAnonymous()
            .Add(WithoutTelemetry);

        return endpoints;
    }

    /// <summary>
    /// Probes aren't traced (design-observability.md). Filtering the request span isn't enough: the checks' own SQL spans
    /// are still sampled and export as one orphan trace per probe. Suppressing instrumentation for the whole endpoint
    /// drops everything the probe causes.
    /// </summary>
    private static void WithoutTelemetry(EndpointBuilder endpoint)
    {
        var inner = endpoint.RequestDelegate!;
        endpoint.RequestDelegate = async context =>
        {
            using var suppressed = SuppressInstrumentationScope.Begin();
            await inner(context);
        };
    }
}
