using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Starter.AppHost;

/// <summary>
/// Everything that differs between Local, dev and prod, resolved once from the AppHost's environment
/// (<c>aspire run</c> → Development; <c>aspire deploy --environment dev|prod</c>). Infrastructure code reads
/// these knobs instead of checking environment names. Each value is the design's default
/// (design-environments.md, "What differs in sizing"); the numeric ones can be overridden per environment with
/// <c>Parameters__&lt;name&gt;</c> (GitHub Environment variables), read when the AppHost builds its model.
/// </summary>
internal sealed record EnvironmentProfile
{
    /// <summary>Local, Dev or Prod.</summary>
    public required string Name { get; init; }

    /// <summary>True for the Azure environments (dev, prod). Local runs containers and emulators instead.</summary>
    public required bool IsAzure { get; init; }

    /// <summary>ASPNETCORE_ENVIRONMENT / DOTNET_ENVIRONMENT for the apps (exact casing; Linux file names are case-sensitive).</summary>
    public required string AppEnvironment { get; init; }

    /// <summary>Second octet of the VNet: 10.10.0.0/16 (dev), 10.20.0.0/16 (prod). Non-overlapping, so either can be peered.</summary>
    public int AddressOctet { get; init; }

    /// <summary>Prod: internal Container Apps environment (no public endpoint). Dev: external + API IP allow rules (difference #1).</summary>
    public bool InternalEnvironment { get; init; }

    /// <summary>Availability zones for the Container Apps environment, SQL, Service Bus and Redis (prod).</summary>
    public bool ZoneRedundant { get; init; }

    /// <summary>Service Bus Premium with a private endpoint (prod); Standard with a public endpoint in dev (difference #2).</summary>
    public bool ServiceBusPrivate { get; init; }

    /// <summary>App Configuration keeps public access, Entra-only, so dev flags can be toggled from a laptop (difference #3).</summary>
    public bool AppConfigurationPublicAccess { get; init; }

    /// <summary><c>developer</c> in dev (Free has no Private Link), <c>standard</c> in prod.</summary>
    public string AppConfigurationSku { get; init; } = "standard";

    /// <summary>The Scalar docs client app registration (dev only, difference #4).</summary>
    public bool DocsClient { get; init; }

    /// <summary>Azure SQL: General Purpose serverless with auto-pause (dev) or provisioned vCores (prod).</summary>
    public bool SqlServerless { get; init; }

    /// <summary>Provisioned vCores for prod's General Purpose database (<c>Parameters__sql_vcores</c>).</summary>
    public int SqlVCores { get; init; } = 2;

    /// <summary>Key Vault purge protection (prod). Once on it can't be turned off.</summary>
    public bool KeyVaultPurgeProtection { get; init; }

    /// <summary>Purge protection on the App Configuration store (prod), as on Key Vault: flags and runtime settings can't be purged.</summary>
    public bool AppConfigurationPurgeProtection { get; init; }

    /// <summary>Azure Managed Redis high availability (prod).</summary>
    public bool RedisHighAvailability { get; init; }

    public int ApiMinReplicas { get; init; }

    public int ApiMaxReplicas { get; init; } = 2;

    /// <summary>At least 1: the outbox relay must always run (design-messaging.md).</summary>
    public int WorkerMinReplicas { get; init; } = 1;

    public int WorkerMaxReplicas { get; init; } = 2;

    /// <summary>Log Analytics / Application Insights retention: 30 days (dev), 90 days (prod).</summary>
    public int LogRetentionDays { get; init; } = 30;

    /// <summary>Log Analytics daily ingestion cap in GB (dev); none in prod, which alerts instead.</summary>
    public double? LogDailyCapGb { get; init; }

    /// <summary>Alert #9: daily billable Log Analytics ingestion in MB (<c>Parameters__ingestion_alert_mb</c>).</summary>
    public int IngestionAlertMb { get; init; } = 5000;

    /// <summary>Comma-separated emails for the action group (<c>Parameters__alert_emails</c>); empty means none.</summary>
    public string AlertEmails { get; init; } = "";

    /// <summary>Prod only: an action group webhook, e.g. an incident tool (<c>Parameters__alert_webhook</c>).</summary>
    public string AlertWebhook { get; init; } = "";

    /// <summary>
    /// Durable Task Scheduler capacity units (<c>Parameters__dts_capacity_units</c>): 0 = Consumption (the default in both
    /// environments, S11), 1-3 = Dedicated. Zone redundancy needs 3 and depends on the region.
    /// </summary>
    public int DtsCapacityUnits { get; init; }

    /// <summary>KEDA's backlog target per Worker replica, per subscription (S10).</summary>
    public int MessagesPerReplica { get; init; } = 10;

    /// <summary>A NAT gateway for a static egress IP (<c>Parameters__nat_gateway=true</c>). Off by default.</summary>
    public bool NatGateway { get; init; }

    public string VnetAddressSpace => $"10.{AddressOctet}.0.0/16";

    public string Subnet(string thirdOctetAndPrefix) => $"10.{AddressOctet}.{thirdOctetAndPrefix}";

    public static readonly EnvironmentProfile Local = new() { Name = "Local", IsAzure = false, AppEnvironment = "Development" };

    public static readonly EnvironmentProfile Dev = new()
    {
        Name = "Dev",
        IsAzure = true,
        AppEnvironment = "Dev",
        AddressOctet = 10,
        AppConfigurationPublicAccess = true,
        AppConfigurationSku = "developer",
        DocsClient = true,
        SqlServerless = true,
        ApiMinReplicas = 0,
        ApiMaxReplicas = 2,
        WorkerMinReplicas = 1,
        WorkerMaxReplicas = 2,
        LogRetentionDays = 30,
        LogDailyCapGb = 1,
        IngestionAlertMb = 800,   // 80% of the dev daily cap
    };

    public static readonly EnvironmentProfile Prod = new()
    {
        Name = "Prod",
        IsAzure = true,
        AppEnvironment = "Prod",
        AddressOctet = 20,
        InternalEnvironment = true,
        ZoneRedundant = true,
        ServiceBusPrivate = true,
        AppConfigurationSku = "standard",
        KeyVaultPurgeProtection = true,
        AppConfigurationPurgeProtection = true,
        RedisHighAvailability = true,
        ApiMinReplicas = 2,
        ApiMaxReplicas = 10,
        WorkerMinReplicas = 2,
        WorkerMaxReplicas = 10,
        LogRetentionDays = 90,
    };

    public static EnvironmentProfile From(IHostEnvironment environment, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        var profile = environment.EnvironmentName.ToUpperInvariant() switch
        {
            "DEVELOPMENT" => Local,
            "DEV" => Dev,
            "PROD" => Prod,
            var other => throw new InvalidOperationException(
                $"Unknown AppHost environment '{other}'. Use `aspire run` (Development) or `aspire deploy --environment dev|prod`."),
        };

        return profile with
        {
            SqlVCores = configuration.GetValue("Parameters:sql_vcores", profile.SqlVCores),
            ApiMaxReplicas = configuration.GetValue("Parameters:api_max_replicas", profile.ApiMaxReplicas),
            WorkerMaxReplicas = configuration.GetValue("Parameters:worker_max_replicas", profile.WorkerMaxReplicas),
            LogRetentionDays = configuration.GetValue("Parameters:log_retention_days", profile.LogRetentionDays),
            NatGateway = configuration.GetValue("Parameters:nat_gateway", profile.NatGateway),
            IngestionAlertMb = configuration.GetValue("Parameters:ingestion_alert_mb", profile.IngestionAlertMb),
            AlertEmails = configuration["Parameters:alert_emails"] ?? profile.AlertEmails,
            AlertWebhook = configuration["Parameters:alert_webhook"] ?? profile.AlertWebhook,
            DtsCapacityUnits = configuration.GetValue("Parameters:dts_capacity_units", profile.DtsCapacityUnits),
            MessagesPerReplica = configuration.GetValue("Parameters:messages_per_replica", profile.MessagesPerReplica),
        };
    }
}
