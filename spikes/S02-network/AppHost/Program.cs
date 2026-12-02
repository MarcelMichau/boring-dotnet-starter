using Aspire.Hosting.Azure;
using Azure.Provisioning.AppConfiguration;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.Network;
using Azure.Provisioning.Sql;

var builder = DistributedApplication.CreateBuilder(args);
var environment = builder.Environment.EnvironmentName;
var prod = environment == "prod";
var octet = prod ? 20 : 10; // dev 10.10.0.0/16, prod 10.20.0.0/16 (design-environments.md)

// --- Network: identical layout in both shapes, NSG on every subnet ---
var vnet = builder.AddAzureVirtualNetwork($"s02-{environment}-vnet", $"10.{octet}.0.0/16");
var acaSubnet = vnet.AddSubnet("aca", $"10.{octet}.0.0/23")
    .AllowInbound(port: "443", from: AzureServiceTags.Internet, protocol: SecurityRuleProtocol.Tcp)
    .AllowInbound(port: "80", from: AzureServiceTags.Internet, protocol: SecurityRuleProtocol.Tcp);
// Aspire's shorthand names rules after the port: port "*" yields an invalid rule name, so list ports explicitly.
// AzureLoadBalancer inbound is already allowed by Azure's default NSG rules.
var peSubnet = vnet.AddSubnet("private-endpoints", $"10.{octet}.2.0/24")
    .AllowInbound(port: "443", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp)   // Key Vault, App Configuration, Service Bus
    .AllowInbound(port: "1433", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp)  // SQL
    .AllowInbound(port: "10000", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp) // Managed Redis
    .AllowInbound(port: "5671-5672", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp) // Service Bus AMQP
    .DenyInbound(from: AzureServiceTags.Internet);
var scriptSubnet = vnet.AddSubnet("deployment-scripts", $"10.{octet}.3.0/27")
    .DenyInbound(from: AzureServiceTags.Internet);

// --- Container Apps: workload profiles (Consumption), VNet-integrated; internal in prod ---
var containerApps = builder.AddAzureContainerAppEnvironment($"s02-{environment}")
    .WithDelegatedSubnet(acaSubnet)
    .WithDashboard(false);
if (prod) containerApps.WithInternalLoadBalancer(vnet);

// --- Data and services, each behind a private endpoint ---
var sql = builder.AddAzureSqlServer($"s02-{environment}-sql")
    .WithAdminDeploymentScriptSubnet(scriptSubnet);
var db = sql.AddDatabase("probe-db")
    .WithDefaultAzureSku();
sql.ConfigureInfrastructure(infra =>
{
    var database = infra.GetProvisionableResources().OfType<SqlDatabase>().Single();
    database.Sku = new SqlSku { Name = "Basic", Tier = "Basic", Capacity = 5 };
    database.MaxSizeBytes = 2_147_483_648;
});
peSubnet.AddPrivateEndpoint(sql);

var probeSecret = builder.AddParameter("probesecret", secret: true);
var keyVault = builder.AddAzureKeyVault($"s02-{environment}-kv");
keyVault.AddSecret("probe-secret", probeSecret);
peSubnet.AddPrivateEndpoint(keyVault);

var appConfig = builder.AddAzureAppConfiguration($"s02-{environment}-appcfg")
    .ConfigureInfrastructure(infra =>
    {
        var store = infra.GetProvisionableResources().OfType<AppConfigurationStore>().Single();
        store.SkuName = prod ? "standard" : "developer";
    });
peSubnet.AddPrivateEndpoint(appConfig);
if (!prod)
{
    // Dev only: keep public access (Entra-only; Aspire disables access keys) so flags can be toggled from a laptop.
    appConfig.ConfigureInfrastructure(infra =>
        infra.GetProvisionableResources().OfType<AppConfigurationStore>().Single().PublicNetworkAccess = AppConfigurationPublicNetworkAccess.Enabled);
}

var redis = builder.AddAzureManagedRedis($"s02-{environment}-redis");
peSubnet.AddPrivateEndpoint(redis);

var serviceBus = builder.AddAzureServiceBus($"s02-{environment}-sb");
var queue = serviceBus.AddServiceBusQueue("probe");
if (prod) peSubnet.AddPrivateEndpoint(serviceBus); // Aspire switches the namespace to Premium

// --- API ---
var api = builder.AddDotnetProject($"s02-{environment}-api", "../Api/S02.Api.csproj")
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints()
    .WithReference(db)
    .WithReference(keyVault)
    .WithReference(appConfig)
    .WithReference(redis)
    .WithReference(queue)
    .WithEnvironment("ProbeShape", environment);

if (!prod)
{
    // Dev only: API ingress IP allow rule (design: developer/office IPs as a parameter).
    var allowedIp = builder.AddParameter("devallowedip");
    api.PublishAsAzureContainerApp((infra, app) =>
    {
        app.Configuration.Ingress.IPSecurityRestrictions.Add(new ContainerAppIPSecurityRestrictionRule
        {
            Name = "allowed",
            IPAddressRange = allowedIp.AsProvisioningParameter(infra),
            Action = ContainerAppIPRuleAction.Allow,
        });
    });
}

builder.Build().Run();
