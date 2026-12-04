using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.Modularity.Configuration;
using Starter.Testing;

namespace Starter.ArchitectureTests;

/// <summary>
/// Where settings live and how runtime settings are read (design-configuration.md, "Runtime settings" and
/// "Configuration sources"), plus the per-environment startup tests ("Tests").
/// </summary>
[TestClass]
public sealed class ConfigurationRuleTests
{
    private const string RuntimeOptionsSuffix = "RuntimeOptions";

    private static readonly string[] s_hosts = ["Api", "Worker", "MigrationService"];

    /// <summary>Connection settings that let the hosts register their clients; nothing connects.</summary>
    private static readonly Dictionary<string, string?> s_fakeWiring = new()
    {
        ["ConnectionStrings:app-db"] = "Server=localhost;Database=unused;Integrated Security=false;User ID=sa;Password=unused;TrustServerCertificate=true",
        ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true",
        //#if (workflows)
        ["ConnectionStrings:workflows"] = "Endpoint=http://localhost:8080;Authentication=None;TaskHub=workflows",
        //#endif
        ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
        ["AzureAd:TenantId"] = "00000000-0000-0000-0000-000000000001",
        ["AzureAd:ClientId"] = "00000000-0000-0000-0000-000000000002",
        ["AzureAd:Audience"] = "api://unused",
    };

    // A key is a host setting or a shared setting, never both. The AppHost sets shared settings as environment
    // variables, which silently override a host's appsettings, so a key in both places would hide the file's value.
    [TestMethod]
    public void SharedSettings_KeyAlsoInAHostsAppSettings_NeverHappens()
    {
        var shared = SharedKeys().ToList();
        var violations = HostSettingsFiles()
            .SelectMany(file => Keys(file).Select(key => (Key: key, File: file)))
            .Join(shared, host => host.Key, sharedKey => sharedKey.Key, (host, sharedKey) =>
                $"{sharedKey.Key} is in the AppHost's {sharedKey.Where} and in {Relative(host.File)}: keep it in one place " +
                "(the AppHost's SharedSettings when more than one host reads it, otherwise the host's appsettings)", StringComparer.OrdinalIgnoreCase)
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "A key is a host setting or a shared setting, never both.");
    }

    // An overlay for an environment no app runs as (a typo such as "Production") would silently never apply.
    [TestMethod]
    public void SharedSettings_OverlayForAnUnknownEnvironment_NeverHappens()
    {
        var violations = AppHostConfiguration().GetSection(SharedSettings.SectionName).GetSection(SharedSettings.EnvironmentsKey).GetChildren()
            .Where(overlay => !SharedSettings.EnvironmentNames.Contains(overlay.Key, StringComparer.Ordinal))
            .Select(overlay => $"SharedSettings:{SharedSettings.EnvironmentsKey}:{overlay.Key} is not an app environment " +
                               $"({string.Join(", ", SharedSettings.EnvironmentNames)})")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Shared-settings overlays are named after an app environment.");
    }

    // In Azure the App Configuration store is the only source of runtime settings; files may hold them for local runs and tests.
    [TestMethod]
    public void RuntimeSettings_OutsideDevelopmentAndTestingFiles_NeverHappen()
    {
        string[] allowed = ["appsettings.Development.json", "appsettings.Testing.json"];
        var violations = HostSettingsFiles()
            .Where(file => !allowed.Contains(file.Name, StringComparer.Ordinal))
            .SelectMany(file => Keys(file).Select(key => (Key: key, Where: Relative(file))))
            .Concat(SharedKeys().Select(shared => (shared.Key, Where: $"the AppHost's {shared.Where}")))
            .Where(setting => setting.Key.StartsWith(RuntimeSettings.SectionPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(setting => $"{setting.Where} sets {setting.Key}: runtime settings live in App Configuration (people own them); " +
                               "files may only set them in appsettings.Development.json or appsettings.Testing.json")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Runtime settings come only from App Configuration in Azure.");
    }

    // Every *RuntimeOptions class goes through AddRuntimeOptions, and nothing reads one through the options interfaces,
    // which would bypass the last-valid-value fallback.
    [TestMethod]
    public void RuntimeOptions_RegisteredWithTheHelperAndReadOnlyThroughIRuntimeOptions()
    {
        var runtimeOptions = SolutionAssemblies.Layers.Keys
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && !type.IsGenericTypeDefinition && type.Name.EndsWith(RuntimeOptionsSuffix, StringComparison.Ordinal))
            .ToList();

        var hosts = s_hosts.Select(host => HostCapture.Build(HostAssembly(host), s_fakeWiring)).ToList();
        try
        {
            var violations = runtimeOptions
                .Where(type => !hosts.Any(host => host.Services.GetService(typeof(IRuntimeOptions<>).MakeGenericType(type)) is not null))
                .Select(type => $"{type.FullName} is not registered with builder.AddRuntimeOptions<{type.Name}, {type.Name}Validator>(\"Runtime:...\", static (section, options) => section.Bind(options))")
                .Concat(OptionsInterfaceParameters()
                    .Select(use => $"{use.Member} takes {use.Parameter}: read a runtime setting through IRuntimeOptions<{use.Options.Name}>.CurrentValue"))
                .ToList();

            DependencyRuleTests.AssertNoViolations(violations, "Runtime settings are registered with AddRuntimeOptions and read through IRuntimeOptions<T>.");
        }
        finally
        {
            hosts.ForEach(host => host.Dispose());
        }
    }

    // Each host starts in each Azure environment: its appsettings.{Env}.json and the AppHost's shared settings bind and pass
    // validation (ValidateOnStart), with fake wiring in place of what provisioning produces.
    [TestMethod]
    [DataRow("Api", "Dev")]
    [DataRow("Api", "Prod")]
    [DataRow("Worker", "Dev")]
    [DataRow("Worker", "Prod")]
    [DataRow("MigrationService", "Dev")]
    [DataRow("MigrationService", "Prod")]
    public async Task Host_AzureEnvironmentSettings_PassStartupValidation(string host, string environment)
    {
        using var built = HostCapture.Build(HostAssembly(host), s_fakeWiring, environment);

        await built.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.CancellationToken);
    }

    // The Worker's job mode starts in each Azure environment too (one Container Apps Job per job). dlq-replay and
    // audit-erase also need their command-line arguments, given at start.
    [TestMethod]
    [DataRow("smoke-test", "Dev")]
    [DataRow("smoke-test", "Prod")]
    [DataRow("housekeeping", "Dev")]
    [DataRow("housekeeping", "Prod")]
    [DataRow("audit-retention", "Dev")]
    [DataRow("audit-retention", "Prod")]
    public async Task Job_AzureEnvironmentSettings_PassStartupValidation(string job, string environment)
    {
        using var built = HostCapture.Build(HostAssembly("Worker"), s_fakeWiring, environment, ["job", job]);

        await built.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.CancellationToken);
    }

    public TestContext TestContext { get; set; } = null!;

    /// <summary>Constructor and method parameters (lambdas included) of type IOptions/IOptionsMonitor/IOptionsSnapshot of a runtime options class.</summary>
    private static IEnumerable<(string Member, string Parameter, Type Options)> OptionsInterfaceParameters()
    {
        Type[] interfaces = [typeof(IOptions<>), typeof(IOptionsMonitor<>), typeof(IOptionsSnapshot<>)];
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        return SolutionAssemblies.Layers.Keys
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetConstructors(All).Cast<MethodBase>().Concat(type.GetMethods(All)))
            .SelectMany(member => member.GetParameters().Select(parameter => (Member: member, parameter.ParameterType)))
            .Where(use => use.ParameterType.IsGenericType
                          && interfaces.Contains(use.ParameterType.GetGenericTypeDefinition())
                          && use.ParameterType.GetGenericArguments()[0] is { IsGenericParameter: false } options
                          && options.Name.EndsWith(RuntimeOptionsSuffix, StringComparison.Ordinal))
            .Select(use =>
            {
                var options = use.ParameterType.GetGenericArguments()[0];
                var name = use.ParameterType.Name[..use.ParameterType.Name.IndexOf('`', StringComparison.Ordinal)];
                return ($"{use.Member.DeclaringType!.FullName}.{use.Member.Name}", $"{name}<{options.Name}>", options);
            });
    }

    private static Assembly HostAssembly(string host) =>
        SolutionAssemblies.InLayer(Layer.Host).Single(a => SolutionAssemblies.NameOf(a) == $"{SolutionAssemblies.RootNamespace}.{host}");

    /// <summary>The AppHost's own appsettings.json, read from the source tree (it holds the shared settings).</summary>
    private static IConfiguration AppHostConfiguration() =>
        new ConfigurationBuilder().AddJsonFile(
            Path.Combine(SolutionAssemblies.RepositoryRoot.FullName, "src", "Hosts", $"{SolutionAssemblies.RootNamespace}.AppHost", "appsettings.json"),
            optional: false, reloadOnChange: false).Build();

    /// <summary>Every shared-settings key, from the base values and from each environment's overlay.</summary>
    private static IEnumerable<(string Key, string Where)> SharedKeys()
    {
        var overlays = $"{SharedSettings.EnvironmentsKey}{ConfigurationPath.KeyDelimiter}";
        foreach (var (key, value) in AppHostConfiguration().GetSection(SharedSettings.SectionName).AsEnumerable(makePathsRelative: true))
        {
            if (value is null)
            {
                continue;
            }

            if (!key.StartsWith(overlays, StringComparison.OrdinalIgnoreCase))
            {
                yield return (key, SharedSettings.SectionName);
                continue;
            }

            var environmentAndKey = key[overlays.Length..];
            var separator = environmentAndKey.IndexOf(ConfigurationPath.KeyDelimiter, StringComparison.Ordinal);
            if (separator > 0)
            {
                yield return (environmentAndKey[(separator + 1)..], $"{SharedSettings.SectionName}:{overlays}{environmentAndKey[..separator]}");
            }
        }
    }

    /// <summary>The appsettings files of the hosts that read shared settings (not the AppHost).</summary>
    private static IEnumerable<FileInfo> HostSettingsFiles() =>
        s_hosts.SelectMany(host => new DirectoryInfo(Path.Combine(SolutionAssemblies.RepositoryRoot.FullName, "src", "Hosts", $"{SolutionAssemblies.RootNamespace}.{host}"))
            .EnumerateFiles("appsettings*.json"));

    /// <summary>A file's keys as configuration sees them, flattened by the JSON provider.</summary>
    private static IEnumerable<string> Keys(FileInfo file) =>
        new ConfigurationBuilder().AddJsonFile(file.FullName, optional: false, reloadOnChange: false).Build()
            .AsEnumerable()
            .Where(pair => pair.Value is not null)
            .Select(pair => pair.Key);

    private static string Relative(FileInfo file) => Path.GetRelativePath(SolutionAssemblies.RepositoryRoot.FullName, file.FullName);
}
