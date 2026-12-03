using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.Configuration;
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

    /// <summary>Runtime-setting rejections (<c>starter.runtime_settings.rejected</c>, design-configuration.md).</summary>
    private const string ConfigurationTelemetry = "Starter.Configuration";

    /// <summary>
    /// Adds the service defaults. Configuration comes first (shared settings, runtime settings and flags; see
    /// <see cref="AppConfiguration"/>), so everything after it, telemetry included, sees the shared settings.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="sharedSettingsFromFiles">
    /// Read shared settings from <c>config/shared*.json</c> even in Azure, without App Configuration as a source. Only
    /// the MigrationService passes true: it writes the snapshot the other hosts load.
    /// </param>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder, bool sharedSettingsFromFiles = false) where TBuilder : IHostApplicationBuilder
    {
        builder.AddAppConfiguration(sharedSettingsFromFiles);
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
        // Redaction (design-observability.md, "Logs"): a property classified as personal data ([PersonalData]) is erased
        // when logged with [LogProperties], whatever the sink. The fallback redactor covers every classification.
        builder.Services.AddRedaction(redaction => redaction.SetFallbackRedactor<ErasingRedactor>());
        builder.Logging.EnableRedaction();

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddMeter(MessagingTelemetry)
                .AddMeter(ConfigurationTelemetry)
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

        // OTLP to the Aspire dashboard locally.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Azure: the Azure Monitor OpenTelemetry Distro to Application Insights (the AppHost injects the connection
        // string). Prod keeps the distro's rate-limited sampling; the shared setting AzureMonitor:SamplingRatio
        // (config/shared.Dev.json: 1.0) replaces it (design-observability.md, "Sampling").
        if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        {
            var samplingRatio = builder.Configuration.GetValue<float?>("AzureMonitor:SamplingRatio");
            var clientId = builder.Configuration["AZURE_CLIENT_ID"];
            builder.Services.AddOpenTelemetry().UseAzureMonitor(options =>
            {
                // Entra-only ingestion: Application Insights has local auth off, and the app's user-assigned identity
                // (AZURE_CLIENT_ID, set by the AppHost) holds Monitoring Metrics Publisher (S12).
                if (!string.IsNullOrEmpty(clientId))
                {
                    options.Credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId));
                }

                // Logs aren't sampled (design-observability.md). The exporter's trace-based log sampler also drops every
                // log written inside a sampled span on .NET 11 (Azure/azure-sdk-for-net#65038, S12).
                options.EnableTraceBasedLogsSampler = false;

                if (samplingRatio is { } ratio)
                {
                    options.SamplingRatio = ratio;
                    options.TracesPerSecond = null;   // takes precedence over SamplingRatio when set
                }
            });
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
