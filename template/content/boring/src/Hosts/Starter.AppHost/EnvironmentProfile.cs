using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Starter.AppHost;

internal sealed record EnvironmentProfile
{
    public required string Name { get; init; }

    public required bool IsAzure { get; init; }

    public required string AppEnvironment { get; init; }

    public int AddressOctet { get; init; }

    public bool InternalEnvironment { get; init; }

    public bool ZoneRedundant { get; init; }

    public bool ServiceBusPrivate { get; init; }

    public bool AppConfigurationPublicAccess { get; init; }

    public string AppConfigurationSku { get; init; } = "standard";

    public bool DocsClient { get; init; }

    public bool SqlServerless { get; init; }

    public int SqlVCores { get; init; } = 2;

    public bool KeyVaultPurgeProtection { get; init; }

    public bool AppConfigurationPurgeProtection { get; init; }

    public int ApiMinReplicas { get; init; }

    public int ApiMaxReplicas { get; init; } = 2;

    public int WorkerMinReplicas { get; init; } = 1;

    public int WorkerMaxReplicas { get; init; } = 2;

    public int LogRetentionDays { get; init; } = 30;

    public double? LogDailyCapGb { get; init; }

    public int IngestionAlertMb { get; init; } = 5000;

    public string AlertEmails { get; init; } = "";

    public string AlertWebhook { get; init; } = "";

    /// <summary>
    /// Durable Task Scheduler capacity units (<c>Parameters__dts_capacity_units</c>): 0 = Consumption (the default in both
    /// environments, S11), 1-3 = Dedicated. Zone redundancy needs 3 and depends on the region.
    /// </summary>
    public int DtsCapacityUnits { get; init; }

    public int MessagesPerReplica { get; init; } = 10;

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
        IngestionAlertMb = 800,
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
