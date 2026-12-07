using Azure.Provisioning.AppContainers;

var builder = DistributedApplication.CreateBuilder(args);

var vnet = builder.AddAzureVirtualNetwork("vnet", "10.16.0.0/16");
var aca = vnet.AddSubnet("aca", "10.16.0.0/23");
builder.AddAzureContainerAppEnvironment("s16-env").WithDelegatedSubnet(aca).WithDashboard(false);

var api = builder.AddDotnetProject("api", "../Api/S16.Api.csproj")
    .WithHttpEndpoint(targetPort: 8080)
    .WithExternalHttpEndpoints()
    .PublishAsAzureContainerApp((_, app) =>
    {
        app.Template.Scale.MinReplicas = 1;
        app.Configuration.Ingress.IPSecurityRestrictions.Add(new ContainerAppIPSecurityRestrictionRule
        {
            Name = "allow-documentation-range",
            IPAddressRange = "203.0.113.10/32",
            Action = ContainerAppIPRuleAction.Allow,
        });
    });

builder.AddDotnetProject("worker", "../Worker/S16.Worker.csproj");

builder.AddDotnetProject("smoke-test", "../Worker/S16.Worker.csproj")
    .WithArgs("job", "smoke-test")
    .WithReference(api)
    .PublishAsScheduledAzureContainerAppJob("*/5 * * * *", (_, job) =>
    {
        job.Configuration.ReplicaTimeout = 120;
        job.Configuration.ReplicaRetryLimit = 0;
    });

builder.Build().Run();
