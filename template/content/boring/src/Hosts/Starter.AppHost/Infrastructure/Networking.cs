using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.Network;

namespace Starter.AppHost.Infrastructure;

/// <summary>The VNet and its subnets; null locally.</summary>
internal sealed record Network(
    IResourceBuilder<AzureVirtualNetworkResource> VirtualNetwork,
    IResourceBuilder<AzureSubnetResource> ContainerApps,
    IResourceBuilder<AzureSubnetResource> PrivateEndpoints,
    IResourceBuilder<AzureSubnetResource> DeploymentScripts);

internal static class Networking
{
    /// <summary>
    /// The same VNet layout in dev and prod (design-environments.md, "Network topology"), with an NSG on every subnet.
    /// Aspire's NSG shorthand names each rule after its port, and <c>*</c> yields a name Azure rejects, so ports are
    /// always explicit (S02). Azure's default rules already allow AzureLoadBalancer and in-VNet traffic.
    /// </summary>
    public static Network? AddNetworking(this IDistributedApplicationBuilder builder, EnvironmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.IsAzure)
        {
            return null;
        }

        var vnet = builder.AddAzureVirtualNetwork("vnet", profile.VnetAddressSpace)
            .ConfigureInfrastructure(infra =>
                infra.Add(new ProvisioningOutput("addressSpace", typeof(string)) { Value = profile.VnetAddressSpace }));

        // External (dev): ingress from the Internet, restricted per app by IP rules. Internal (prod): from the VNet only.
        var ingressFrom = profile.InternalEnvironment ? AzureServiceTags.VirtualNetwork : AzureServiceTags.Internet;
        var aca = vnet.AddSubnet("aca", profile.Subnet("0.0/23"))   // can't be resized once the environment exists
            .AllowInbound(port: "443", from: ingressFrom, protocol: SecurityRuleProtocol.Tcp)
            .AllowInbound(port: "80", from: ingressFrom, protocol: SecurityRuleProtocol.Tcp);

        var privateEndpoints = vnet.AddSubnet("private-endpoints", profile.Subnet("2.0/24"))
            .AllowInbound(port: "443", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp)       // Key Vault, App Configuration, Service Bus
            .AllowInbound(port: "1433", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp)      // SQL
            .AllowInbound(port: "10000", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp)     // Managed Redis
            .AllowInbound(port: "5671-5672", from: AzureServiceTags.VirtualNetwork, protocol: SecurityRuleProtocol.Tcp) // Service Bus AMQP
            .DenyInbound(from: AzureServiceTags.Internet);

        // Aspire's in-VNet deployment script for SQL behind a private endpoint (delegated by WithAdminDeploymentScriptSubnet).
        var deploymentScripts = vnet.AddSubnet("deployment-scripts", profile.Subnet("3.0/27"))
            .DenyInbound(from: AzureServiceTags.Internet);

        // No subnet may start SSH or RDP sessions to other hosts (PSRule Azure.NSG.LateralTraversal).
        foreach (var subnet in new[] { aca, privateEndpoints, deploymentScripts })
        {
            subnet.DenyOutbound(port: "22", to: AzureServiceTags.VirtualNetwork)
                .DenyOutbound(port: "3389", to: AzureServiceTags.VirtualNetwork);
        }

        // Private endpoints never call out (Azure.VNET.PrivateSubnet). The other subnets need egress: Container Apps
        // pulls images and calls Azure services, and the deployment script's container instance pulls its image.
        vnet.ConfigureInfrastructure(infra =>
            infra.GetProvisionableResources().OfType<SubnetResource>().Single(subnet => subnet.BicepIdentifier.Contains("private_endpoints", StringComparison.Ordinal))
                .DefaultOutboundAccess = false);

        // 10.x.4.0/22 stays free for a gateway, jump host or Application Gateway.

        if (profile.NatGateway)
        {
            aca.WithNatGateway(builder.AddNatGateway("nat"));   // a static egress IP for allow-listing by third parties
        }

        return new Network(vnet, aca, privateEndpoints, deploymentScripts);
    }
}
