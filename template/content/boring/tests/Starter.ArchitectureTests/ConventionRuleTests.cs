using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Starter.Messaging;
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

    // Rule 15: every *Options class (one bound to a section) has a validator registered with ValidateOnStart.
    [TestMethod]
    public void OptionsClasses_AreValidatedOnStart()
    {
        using var api = new ApiFactory();
        var services = api.Services;
        var validatedOnStart = ValidatedOnStart(services);

        var violations = SolutionAssemblies.Layers.Keys
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && type.Name.EndsWith("Options", StringComparison.Ordinal)
                           && type.GetField("SectionName", BindingFlags.Public | BindingFlags.Static) is not null)
            .SelectMany(type => (string[])[
                .. services.GetService(typeof(IValidateOptions<>).MakeGenericType(type)) is null ? new[] { $"{type.FullName} has no registered IValidateOptions<> ([OptionsValidator])" } : [],
                .. validatedOnStart.Contains(type) ? [] : new[] { $"{type.FullName} is not validated on start (.ValidateOnStart())" },
            ])
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Every options class is validated on start (rule 15).");
    }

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

        Assert.Contains(typeof(Starter.Modularity.ApiOptions), types, "The ValidateOnStart probe no longer works; this rule would pass vacuously.");
        return types;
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

    [GeneratedRegex(@"V\d+$")]
    private static partial Regex VersionSuffix();
}
