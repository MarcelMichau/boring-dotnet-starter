using Aspire.Hosting.Azure;
using Azure.Provisioning.ApplicationInsights;
using Azure.Provisioning.OperationalInsights;

namespace Starter.AppHost.Infrastructure;

/// <summary>Log Analytics + Application Insights; both null locally (OTLP to the Aspire dashboard).</summary>
internal sealed record Telemetry(
    IResourceBuilder<AzureLogAnalyticsWorkspaceResource>? Logs,
    IResourceBuilder<AzureApplicationInsightsResource>? Insights);

internal static class Observability
{
    /// <summary>
    /// One Log Analytics workspace per environment, shared by Application Insights and the Container Apps environment.
    /// Retention 30 days (dev) / 90 days (prod); a daily cap in dev only (design-observability.md, "Cost controls").
    /// Entra-only ingestion (local auth off, Monitoring Metrics Publisher per app identity), alerts and the Grafana
    /// dashboard wait for spikes S12 and S15.
    /// </summary>
    public static Telemetry AddObservability(this IDistributedApplicationBuilder builder, EnvironmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.IsAzure)
        {
            return new Telemetry(null, null);
        }

        var logs = builder.AddAzureLogAnalyticsWorkspace("logs")
            .ConfigureInfrastructure(infra =>
            {
                var workspace = infra.GetProvisionableResources().OfType<OperationalInsightsWorkspace>().Single();
                workspace.RetentionInDays = profile.LogRetentionDays;
                if (profile.LogDailyCapGb is { } cap)
                {
                    workspace.WorkspaceCapping = new OperationalInsightsWorkspaceCapping { DailyQuotaInGB = cap };
                }
            });

        var insights = builder.AddAzureApplicationInsights("insights")
            .WithLogAnalyticsWorkspace(logs)
            .ConfigureInfrastructure(infra =>
                infra.GetProvisionableResources().OfType<ApplicationInsightsComponent>().Single().RetentionInDays = profile.LogRetentionDays);

        return new Telemetry(logs, insights);
    }
}
