using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.OperationalInsights;
using Azure.Provisioning.Primitives;
using Azure.Provisioning.Roles;
using Azure.Provisioning.Storage;
using Starter.AppHost.Infrastructure;

namespace Starter.ArchitectureTests;

[TestClass]
public sealed class AzureNamesTests
{
    private const string Identity = "Microsoft.ManagedIdentity/userAssignedIdentities";
    private const int LongestEnvironment = 4;

    private static readonly ResourceNameRequirements s_keyVault = new KeyVaultService("kv").GetResourceNameRequirements();
    private static readonly ResourceNameRequirements s_storage = new StorageAccount("st").GetResourceNameRequirements();
    private static readonly ResourceNameRequirements s_identity = new UserAssignedIdentity("id").GetResourceNameRequirements();
    private static readonly ResourceNameRequirements s_workspace = new OperationalInsightsWorkspace("log").GetResourceNameRequirements();

    [TestMethod]
    public void Issue_GloballyUniqueTypes_EndWithTheResourceGroupSuffix()
    {
        var names = new AzureNames("acme-shop", "dev", LongestEnvironment);

        Assert.AreEqual(new AzureName("kv-acme-shop-dev-", 4), names.Issue("Microsoft.KeyVault/vaults", "kv", s_keyVault));
        Assert.AreEqual(new AzureName("stacmeshopdev", 4), names.Issue("Microsoft.Storage/storageAccounts", "st", s_storage));
        Assert.AreEqual(new AzureName("dts-acme-shop-dev-", 4),
            names.Issue("Microsoft.DurableTask/schedulers", "workflows", AzureNames.DurableTaskScheduler));
    }

    [TestMethod]
    public void Issue_ResourceGroupScopedTypes_HaveNoSuffix()
    {
        var names = new AzureNames("acme-shop", "dev", LongestEnvironment);
        var environment = new ContainerAppManagedEnvironment("cae").GetResourceNameRequirements();

        Assert.AreEqual(new AzureName("log-acme-shop-dev", 0),
            names.Issue("Microsoft.OperationalInsights/workspaces", "log", s_workspace));
        Assert.AreEqual(new AzureName("cae-acme-shop-dev", 0), names.Issue("Microsoft.App/managedEnvironments", "cae", environment));
        Assert.AreEqual(new AzureName("id-acme-shop-dev-api", 0), names.Issue(Identity, "api_identity", s_identity, "api"));
        Assert.AreEqual(new AzureName("pep-acme-shop-dev-workflows", 0),
            names.Issue("Microsoft.Network/privateEndpoints", "workflows", AzureNames.PrivateEndpoint, "workflows"));
    }

    [TestMethod]
    public void ToBicep_SuffixLength_RendersTheResourceGroupSuffixOnlyWhenSet()
    {
        Assert.AreEqual("'kv-acme-shop-dev-${take(uniqueString(resourceGroup().id), 4)}'", new AzureName("kv-acme-shop-dev-", 4).ToBicep().ToString());
        Assert.AreEqual("'stacmeshopdev${take(uniqueString(resourceGroup().id), 6)}'", new AzureName("stacmeshopdev", 6).ToBicep().ToString());
        Assert.AreEqual("'log-acme-shop-dev'", new AzureName("log-acme-shop-dev", 0).ToBicep().ToString());
    }

    [TestMethod]
    public void Constructor_LongApplicationName_CutsOnceForEveryTypeAndEnvironment()
    {
        const string solution = "Contoso.SupplyChain.Platform.Services";
        var prod = new AzureNames(solution, "prod", LongestEnvironment);
        var dev = new AzureNames(solution, "dev", LongestEnvironment);

        var keyVault = prod.Issue("Microsoft.KeyVault/vaults", "kv", s_keyVault);
        Assert.AreEqual(new AzureName("kv-contoso-sup-prod-", 4), keyVault);
        Assert.AreEqual(s_keyVault.MaxLength, keyVault.Prefix.Length + keyVault.SuffixLength);
        Assert.AreEqual(new AzureName("stcontososupprod", 4), prod.Issue("Microsoft.Storage/storageAccounts", "st", s_storage));
        Assert.AreEqual(new AzureName("kv-contoso-sup-dev-", 4), dev.Issue("Microsoft.KeyVault/vaults", "kv", s_keyVault));
        Assert.AreEqual(11, AzureNames.MaxApplicationLength(LongestEnvironment));
    }

    [TestMethod]
    public void Constructor_ShortNameValue_IsSluggedAndNeverEndsWithAHyphen()
    {
        Assert.AreEqual(new AzureName("log-contoso-sc-dev", 0),
            new AzureNames("Contoso SC", "dev", LongestEnvironment).Issue("Microsoft.OperationalInsights/workspaces", "log", s_workspace));
        Assert.AreEqual(new AzureName("log-abcdefghij-dev", 0),
            new AzureNames("abcdefghij-klm", "dev", LongestEnvironment).Issue("Microsoft.OperationalInsights/workspaces", "log", s_workspace));
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => new AzureNames("-x-", "dev", LongestEnvironment));
        StringAssert.Contains(error.Message, "at least two letters or digits");
    }

    [TestMethod]
    public void Issue_TwoOwnersWithTheSameName_FailsAndTheSameOwnerMayRepeat()
    {
        var names = new AzureNames("acme-shop", "dev", LongestEnvironment);
        var first = names.Issue(Identity, "api_identity", s_identity, "api");

        Assert.AreEqual(first, names.Issue(Identity, "api_identity", s_identity, "api"));
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => names.Issue(Identity, "api_mi", s_identity, "api"));
        StringAssert.Contains(error.Message, "'api_mi' and 'api_identity' would both be named 'id-acme-shop-dev-api'");
    }

    [TestMethod]
    public void Issue_InvalidRequests_FailThePublish()
    {
        var names = new AzureNames("acme-shop", "dev", LongestEnvironment);

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(
            () => names.Issue("Microsoft.Web/sites", "web", s_identity)).Message, "No Azure naming rule for 'Microsoft.Web/sites'");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(
            () => names.Issue(Identity, "api_identity", s_identity)).Message, "need a component");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(
            () => names.Issue(Identity, "api_identity", s_identity, new string('a', s_identity.MaxLength))).Message, "can't fit");
    }

    [TestMethod]
    [DataRow(Identity, "api_identity", "api")]
    [DataRow(Identity, "smoke_test_mi", "smoke-test")]
    [DataRow("Microsoft.Network/networkSecurityGroups", "aca_nsg", "aca")]
    [DataRow("Microsoft.Network/privateEndpoints", "private_endpoints_sql_pe", "sql")]
    [DataRow("Microsoft.Network/publicIPAddresses", "nat_pip", "nat-pip")]
    public void Component_BicepIdentifier_DropsTheTypeSpecificAffixes(string resourceType, string bicepIdentifier, string expected) =>
        Assert.AreEqual(expected, AzureNames.Component(resourceType, bicepIdentifier));
}
