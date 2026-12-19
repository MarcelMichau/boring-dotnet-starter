using System.Text;
using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.KeyVault;
using Azure.Provisioning.Primitives;
using Microsoft.Extensions.DependencyInjection;

namespace Starter.AppHost.Infrastructure;

internal sealed class AzureNames
{
    public const string ShortName = "azure-short-name";

    private const int SuffixLength = 4;

    private static readonly Dictionary<string, AzureNameRule> s_rules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.KeyVault/vaults"] = new("kv", Global: true),
        ["Microsoft.ServiceBus/namespaces"] = new("sbns", Global: true),
        ["Microsoft.Sql/servers"] = new("sql", Global: true),
        ["Microsoft.AppConfiguration/configurationStores"] = new("appcs", Global: true),
        ["Microsoft.Storage/storageAccounts"] = new("st", Global: true),
        ["Microsoft.ContainerRegistry/registries"] = new("cr", Global: true),
        ["Microsoft.DurableTask/schedulers"] = new("dts", Global: true),
        ["Microsoft.OperationalInsights/workspaces"] = new("log"),
        ["Microsoft.Insights/components"] = new("appi"),
        ["Microsoft.App/managedEnvironments"] = new("cae", AllowHyphens: true),
        ["Microsoft.Network/virtualNetworks"] = new("vnet"),
        ["Microsoft.Network/natGateways"] = new("ng"),
        ["Microsoft.ManagedIdentity/userAssignedIdentities"] = new("id", HasComponent: true),
        ["Microsoft.Network/networkSecurityGroups"] = new("nsg", HasComponent: true),
        ["Microsoft.Network/privateEndpoints"] = new("pep", HasComponent: true),
        ["Microsoft.Network/publicIPAddresses"] = new("pip", HasComponent: true),
    };

    private readonly Dictionary<string, string> _issued = new(StringComparer.Ordinal);

    private readonly string _application;

    private readonly string _environment;

    public AzureNames(string application, string environment, int longestEnvironment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(application);
        ArgumentException.ThrowIfNullOrWhiteSpace(environment);
        _environment = Slug(environment);
        var maxLength = MaxApplicationLength(Math.Max(longestEnvironment, _environment.Length));
        var slug = Slug(application);
        _application = slug.Length <= maxLength ? slug : slug[..maxLength].TrimEnd('-');
        if (_application.Length < 2)
        {
            throw new InvalidOperationException($"The Azure short name '{application}' needs at least two letters or digits.");
        }
    }

    public static int MaxApplicationLength(int environmentLength)
    {
        var keyVault = new KeyVaultService("kv").GetResourceNameRequirements().MaxLength;
        return keyVault - s_rules["Microsoft.KeyVault/vaults"].Abbreviation.Length - environmentLength - SuffixLength - 3;
    }

    public static readonly ResourceNameRequirements DurableTaskScheduler = new(3, 64,
        ResourceNameCharacters.LowercaseLetters | ResourceNameCharacters.UppercaseLetters | ResourceNameCharacters.Numbers | ResourceNameCharacters.Hyphen);

    public static readonly ResourceNameRequirements PrivateEndpoint = new(2, 64,
        ResourceNameCharacters.LowercaseLetters | ResourceNameCharacters.UppercaseLetters | ResourceNameCharacters.Numbers | ResourceNameCharacters.Hyphen);

    public static void Register(IDistributedApplicationBuilder builder, EnvironmentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.AzureNames is not { } names)
        {
            return;
        }

        var resolver = new Resolver(names);
        builder.Services.Configure<AzureProvisioningOptions>(options =>
            options.ProvisioningBuildOptions.InfrastructureResolvers.Insert(0, resolver));
    }

    private AzureName For(string resourceType, ResourceNameRequirements requirements, string? component = null)
    {
        if (!s_rules.TryGetValue(resourceType, out var rule))
        {
            throw new InvalidOperationException(
                $"No Azure naming rule for '{resourceType}'. Add its Cloud Adoption Framework abbreviation to {nameof(AzureNames)}.");
        }

        if (rule.HasComponent && string.IsNullOrEmpty(component))
        {
            throw new InvalidOperationException($"'{resourceType}' names need a component, because a resource group can hold several.");
        }

        var hyphens = rule.AllowHyphens || requirements.ValidCharacters.HasFlag(ResourceNameCharacters.Hyphen);
        var separator = hyphens ? "-" : "";
        var parts = new List<string> { rule.Abbreviation, "", _environment };
        if (rule.HasComponent)
        {
            parts.Add(Slug(component!));
        }

        var suffixLength = rule.Global ? SuffixLength : 0;
        var fixedLength = parts.Sum(part => Normalize(part, hyphens).Length)
            + separator.Length * (rule.Global ? parts.Count : parts.Count - 1) + suffixLength;
        var budget = requirements.MaxLength - fixedLength;
        if (budget < 2)
        {
            throw new InvalidOperationException(
                $"An Azure name for '{resourceType}' can't fit in {requirements.MaxLength} characters with component '{component}'.");
        }

        var application = Normalize(_application, hyphens);
        if (application.Length > budget)
        {
            throw new InvalidOperationException(
                $"The Azure short name '{_application}' doesn't fit a '{resourceType}' name of {requirements.MaxLength} characters. Use at most {budget} characters.");
        }

        parts[1] = application;
        var prefix = string.Join(separator, parts.Select(part => Normalize(part, hyphens))) + (rule.Global ? separator : "");
        if (prefix.Length + suffixLength < requirements.MinLength)
        {
            throw new InvalidOperationException($"The Azure name '{prefix}' is shorter than the {requirements.MinLength} characters '{resourceType}' needs.");
        }

        return new AzureName(prefix, suffixLength);
    }

    public AzureName Issue(string resourceType, string owner, ResourceNameRequirements requirements, string? component = null)
    {
        var name = For(resourceType, requirements, component);
        var key = $"{resourceType}/{name.Prefix}";
        if (_issued.TryGetValue(key, out var existing) && existing != owner)
        {
            throw new InvalidOperationException(
                $"'{owner}' and '{existing}' would both be named '{name.Prefix}'. Give one of them a component in {nameof(AzureNames)}.");
        }

        _issued[key] = owner;
        return name;
    }

    internal static string Component(string resourceType, string bicepIdentifier)
    {
        var (prefix, suffix) = resourceType switch
        {
            "Microsoft.ManagedIdentity/userAssignedIdentities" => ("", bicepIdentifier.EndsWith("_mi", StringComparison.Ordinal) ? "_mi" : "_identity"),
            "Microsoft.Network/networkSecurityGroups" => ("", "_nsg"),
            "Microsoft.Network/privateEndpoints" => ("private_endpoints_", "_pe"),
            _ => ("", ""),
        };

        var component = bicepIdentifier;
        if (prefix.Length > 0 && component.StartsWith(prefix, StringComparison.Ordinal))
        {
            component = component[prefix.Length..];
        }

        if (suffix.Length > 0 && component.EndsWith(suffix, StringComparison.Ordinal))
        {
            component = component[..^suffix.Length];
        }

        return Slug(component.Replace('_', '-'));
    }

    private static string Normalize(string part, bool hyphens) => hyphens ? part : part.Replace("-", "", StringComparison.Ordinal);

    private static string Slug(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }

    private sealed record AzureNameRule(string Abbreviation, bool Global = false, bool HasComponent = false, bool AllowHyphens = false);

    private sealed class Resolver(AzureNames names) : ResourceNamePropertyResolver
    {
        public override BicepValue<string>? ResolveName(
            ProvisioningBuildOptions options, ProvisionableResource resource, ResourceNameRequirements requirements)
        {
            var component = AzureNames.Component(resource.ResourceType, resource.BicepIdentifier);
            var name = names.Issue(resource.ResourceType, resource.BicepIdentifier, requirements, component);
            return name.ToBicep();
        }
    }
}

internal sealed record AzureName(string Prefix, int SuffixLength)
{
    public BicepValue<string> ToBicep() => SuffixLength > 0
        ? BicepFunction.Interpolate($"{Prefix}{BicepFunction.Take(BicepFunction.GetUniqueString(BicepFunction.GetResourceGroup().Id), SuffixLength)}")
        : Prefix;
}
