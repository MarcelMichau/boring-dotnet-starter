using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Starter.Messaging;
using Starter.Modularity.Jobs;
using Starter.SharedKernel;
using Starter.Testing;

namespace Starter.ArchitectureTests;

/// <summary>Messaging, configuration and audit conventions (design-testing.md, layer 4, rules 13-15 and 17).</summary>
[TestClass]
public sealed partial class ConventionRuleTests
{
    // Rule 13: every IIntegrationEventHandler<T> is covered by a subscription filter in its module's messaging description.
    [TestMethod]
    public void IntegrationEventHandlers_AreCoveredByTheirModulesSubscription()
    {
        var violations = new List<string>();
        foreach (var module in SolutionAssemblies.InLayer(Layer.Module))
        {
            var description = EntryPoint(module)?.GetProperty("Messaging", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as MessagingDescription;
            var handled = module.GetTypes()
                .SelectMany(type => type.GetInterfaces())
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>))
                .Select(i => i.GetGenericArguments()[0]);

            foreach (var eventType in handled)
            {
                var subject = SubjectOf(eventType);
                if (description is null || !description.Subscriptions.Any(s => s.Subjects.Contains(subject)))
                {
                    violations.Add($"{SolutionAssemblies.NameOf(module)} handles {eventType.Name} ({subject}) but no subscription in its Messaging description lets it through.");
                }
            }
        }

        DependencyRuleTests.AssertNoViolations(violations, "Every integration event handler is covered by a subscription filter (rule 13).");
    }

    // Rule 14: every integration event type ends in a version suffix and lives in a .Contracts project.
    [TestMethod]
    public void IntegrationEvents_AreVersionedContracts()
    {
        var violations = SolutionAssemblies.Layers.Keys
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsInterface: false, IsAbstract: false } && type.IsAssignableTo(typeof(IIntegrationEvent)))
            .SelectMany(type => (string[])[
                .. VersionSuffix().IsMatch(type.Name) ? [] : new[] { $"{type.FullName} must end in a version suffix (V1, V2, ...)" },
                .. SolutionAssemblies.Layers[type.Assembly] == Layer.ModuleContracts ? [] : new[] { $"{type.FullName} must live in a .Contracts project" },
            ])
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Integration events are versioned and live in .Contracts (rule 14).");
    }

    // Rule 15: every *Options class (one bound to a section) has a validator registered with ValidateOnStart, in the
    // hosts that use it: the API, the Worker (and its job mode) and the MigrationService, each built from its real Program.cs.
    [TestMethod]
    public void OptionsClasses_AreValidatedOnStart()
    {
        using var api = new ApiFactory();
        using var worker = HostCapture.Build(HostAssembly("Worker"), FakeWiring);
        using var migrations = HostCapture.Build(HostAssembly("MigrationService"), FakeWiring);
        // Each job builds its own host with only its own settings: the smoke test, the platform's and the modules' jobs.
        string[] jobNames = ["smoke-test", .. PlatformJobs.All.Select(job => job.Name), .. ModuleJobs().Select(job => job.Name)];
        var jobs = jobNames.Select(job => HostCapture.Build(HostAssembly("Worker"), FakeWiring, arguments: ["job", job])).ToList();
        IServiceProvider[] hosts = [api.Services, worker.Services, migrations.Services, .. jobs.Select(job => job.Services)];

        var validatedOnStart = hosts.SelectMany(ValidatedOnStart).ToHashSet();
        Assert.Contains(typeof(Starter.Modularity.ApiOptions), validatedOnStart, "The ValidateOnStart probe no longer works; this rule would pass vacuously.");

        var violations = SolutionAssemblies.Layers.Keys
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.Name.EndsWith("Options", StringComparison.Ordinal)
                           && type.GetField("SectionName", BindingFlags.Public | BindingFlags.Static) is not null)
            .SelectMany(type => (string[])[
                .. hosts.Any(host => host.GetService(typeof(IValidateOptions<>).MakeGenericType(type)) is not null) ? [] : new[] { $"{type.FullName} has no registered IValidateOptions<> ([OptionsValidator])" },
                .. validatedOnStart.Contains(type) ? [] : new[] { $"{type.FullName} is not validated on start (.ValidateOnStart())" },
            ])
            .ToList();

        foreach (var job in jobs)
        {
            job.Dispose();
        }

        DependencyRuleTests.AssertNoViolations(violations, "Every options class is validated on start (rule 15).");
    }

    /// <summary>Every module's job descriptions (<c>&lt;Module&gt;Module.Jobs</c>).</summary>
    private static IEnumerable<JobDescription> ModuleJobs() => SolutionAssemblies.InLayer(Layer.Module)
        .SelectMany(assembly => assembly.GetExportedTypes())
        .Select(type => type.GetProperty("Jobs", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
        .OfType<IEnumerable<JobDescription>>()
        .SelectMany(jobs => jobs);

    /// <summary>Connection settings that let the hosts register their clients; nothing connects.</summary>
    private static readonly Dictionary<string, string?> FakeWiring = new()
    {
        ["ConnectionStrings:app-db"] = "Server=localhost;Database=unused;Integrated Security=false;User ID=sa;Password=unused;TrustServerCertificate=true",
        ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true",
        //#if (workflows)
        ["ConnectionStrings:workflows"] = "Endpoint=http://localhost:8080;Authentication=None;TaskHub=workflows",
        //#endif
    };

    private static Assembly HostAssembly(string host) => SolutionAssemblies.InLayer(Layer.Host).Single(a => SolutionAssemblies.NameOf(a) == $"{SolutionAssemblies.RootNamespace}.{host}");

    /// <summary>
    /// The options types registered with <c>ValidateOnStart()</c>. Gap filled: Microsoft.Extensions.Options doesn't expose
    /// this list; each call registers an <c>IConfigureOptions&lt;StartupValidatorOptions&gt;</c> closed over
    /// <c>IOptionsMonitor&lt;TOptions&gt;</c>, which is what this reads.
    /// </summary>
    private static HashSet<Type> ValidatedOnStart(IServiceProvider services)
    {
        var startupOptions = typeof(IValidateOptions<>).Assembly.GetType("Microsoft.Extensions.Options.StartupValidatorOptions", throwOnError: true)!;
        var types = services.GetServices(typeof(IConfigureOptions<>).MakeGenericType(startupOptions))
            .SelectMany(configure => configure!.GetType().GetGenericArguments())
            .Where(argument => argument.IsGenericType && argument.GetGenericTypeDefinition() == typeof(IOptionsMonitor<>))
            .Select(argument => argument.GetGenericArguments()[0])
            .ToHashSet();

        return types;
    }

    // Rule 18 (names): our ActivitySources and Meters are named Starter.* (or the host's application name, which is
    // Starter.<Host>), and our instruments starter.*. Tags are checked at run time by MetricTagRecorder.
    [TestMethod]
    public void TelemetryNames_AreUnderTheRootNamespace()
    {
        var root = SolutionAssemblies.RootNamespace;
        var violations = new List<string>();
        var checkedNames = 0;
        foreach (var type in SolutionAssemblies.Layers.Keys.SelectMany(assembly => assembly.GetTypes()).Where(type => !type.ContainsGenericParameters))
        {
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.IsLiteral && field.Name == "TelemetryName" && field.GetRawConstantValue() is string constant && !constant.StartsWith($"{root}.", StringComparison.Ordinal))
                {
                    violations.Add($"{type.FullName}.{field.Name} = '{constant}' is not {root}.*");
                }

                if (field.IsLiteral || !(field.FieldType == typeof(ActivitySource) || field.FieldType == typeof(Meter) || typeof(Instrument).IsAssignableFrom(field.FieldType)))
                {
                    continue;
                }

                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                var (name, expected) = field.GetValue(null) switch
                {
                    ActivitySource source => (source.Name, $"{root}."),
                    Meter meter => (meter.Name, $"{root}."),
                    Instrument instrument => (instrument.Name, $"{root.ToLowerInvariant()}."),
                    _ => (null, ""),
                };
                checkedNames += name is null ? 0 : 1;
                if (name is not null && !name.StartsWith(expected, StringComparison.Ordinal))
                {
                    violations.Add($"{type.FullName}.{field.Name} is named '{name}', not {expected}*");
                }
            }
        }

        Assert.IsGreaterThan(3, checkedNames, "No telemetry fields were found; this rule would pass vacuously.");
        DependencyRuleTests.AssertNoViolations(violations, "Telemetry names are under the root namespace (rule 18).");
    }

    // Rule 16: every feature-flag constant has [FeatureFlag(Owner, RemoveBy)], and the build fails once RemoveBy has passed.
    [TestMethod]
    public void FeatureFlags_HaveAnOwnerAndAnUnexpiredRemovalDate()
    {
        var today = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
        var flags = SolutionAssemblies.InLayer(Layer.Module)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Name.EndsWith("Features", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field is { IsLiteral: true } && field.FieldType == typeof(string));

        var violations = flags.SelectMany(field =>
        {
            var name = $"{field.DeclaringType!.Name}.{field.Name}";
            var value = (string)field.GetRawConstantValue()!;
            var attribute = field.GetCustomAttribute<Starter.Modularity.Features.FeatureFlagAttribute>();
            if (attribute is null || string.IsNullOrWhiteSpace(attribute.Owner))
            {
                return [$"{name} needs [FeatureFlag(Owner = \"<team>\", RemoveBy = \"yyyy-MM-dd\")]"];
            }

            if (!DateOnly.TryParseExact(attribute.RemoveBy, "yyyy-MM-dd", out var removeBy))
            {
                return [$"{name}: RemoveBy '{attribute.RemoveBy}' is not a yyyy-MM-dd date"];
            }

            return (string[])[
                .. removeBy < today ? new[] { $"{name} ('{value}') was due for removal on {attribute.RemoveBy}: delete the code path, deploy, then delete the flag" } : [],
                .. FlagName().IsMatch(value) ? [] : new[] { $"{name}: '{value}' must be <Module>.<Feature> with no ':'" },
            ];
        }).ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Feature flags carry an owner and a removal date that hasn't passed (rule 16).");
    }

    // Rule 17: every aggregate root implements IAuditable or is marked [NotAudited] with a justification.
    [TestMethod]
    public void AggregateRoots_AreAuditedOrJustified()
    {
        var violations = SolutionAssemblies.InLayer(Layer.Module)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsAssignableTo(typeof(AggregateRoot)) && !type.IsAbstract)
            .Where(type => !type.IsAssignableTo(typeof(IAuditable))
                           || type.GetCustomAttribute<NotAuditedAttribute>() is { Justification: "" })
            .Select(type => $"{type.FullName} is neither audited nor opted out with a justification")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Aggregates are audited unless explicitly justified (rule 17).");
    }

    private static Type? EntryPoint(Assembly module) =>
        module.GetExportedTypes().SingleOrDefault(type => type.Name.EndsWith("Module", StringComparison.Ordinal) && type is { IsAbstract: true, IsSealed: true });

    private static string SubjectOf(Type eventType) =>
        eventType.GetProperty("Subject", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string
            ?? throw new InvalidOperationException($"{eventType.Name} has no static Subject.");

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*\.[A-Z][A-Za-z0-9]*$")]
    private static partial Regex FlagName();

    [GeneratedRegex(@"V\d+$")]
    private static partial Regex VersionSuffix();
}
