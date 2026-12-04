using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Extensions;
using Microsoft.EntityFrameworkCore;
using Starter.Modularity;
using Starter.Modules;

namespace Starter.ArchitectureTests;

/// <summary>
/// Rule 10 (design-solution-layout.md) / rule 19 (design-testing.md): every module is part of the application through
/// the module catalog, and only through it. Registration is explicit (one <c>ModuleCatalog.All</c> line per module, no
/// assembly scanning), so a forgotten line would silently leave a module's endpoints, consumers, jobs, migrations,
/// topic and permissions out. These tests fail and name what to add.
/// </summary>
[TestClass]
public sealed class RegistrationRuleTests
{
    private static readonly string s_catalogFile = $"src/Modules/{SolutionAssemblies.CatalogProjectName}/ModuleCatalog.cs";

    // Every module project in the solution is referenced by the catalog project, so its assembly is there to list.
    [TestMethod]
    public void ModuleProjects_InTheSolution_AreReferencedByTheCatalog()
    {
        var catalog = SolutionAssemblies.RepositoryRoot.EnumerateFiles($"{SolutionAssemblies.CatalogProjectName}.csproj", SearchOption.AllDirectories).Single();
        var referenced = SolutionAssemblies.ModuleProjectReferences(catalog);

        var violations = SolutionAssemblies.ModuleProjectsInSolution()
            .Except(referenced, StringComparer.OrdinalIgnoreCase)
            .Select(project => $"{project} isn't referenced by the module catalog. Run " +
                               $"`dotnet reference add {project} --project src/Modules/{SolutionAssemblies.CatalogProjectName}`.")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Every module project is referenced by the module catalog (rule 10).");
    }

    // Every module has one entry point, listed once in ModuleCatalog.All; listing one twice would register it twice.
    [TestMethod]
    public void ModuleCatalog_ListsEveryModule_ExactlyOnce()
    {
        var violations = new List<string>();
        foreach (var module in SolutionAssemblies.InLayer(Layer.Module))
        {
            var entryPoints = module.GetExportedTypes().Where(type => type.IsAssignableTo(typeof(IModule)) && !type.IsAbstract).ToList();
            if (entryPoints.Count != 1)
            {
                violations.Add($"{SolutionAssemblies.NameOf(module)} has {entryPoints.Count} public IModule classes; a module has exactly one entry point.");
                continue;
            }

            var entryPoint = entryPoints[0];
            var listed = ModuleCatalog.All.Count(listedModule => listedModule.GetType() == entryPoint);
            if (listed == 0)
            {
                violations.Add($"{entryPoint.FullName} isn't in ModuleCatalog.All. Add `new {entryPoint.FullName}(),` to {s_catalogFile} " +
                               "(the line `dotnet new boring-module` printed).");
            }
            else if (listed > 1)
            {
                violations.Add($"{entryPoint.FullName} is in ModuleCatalog.All {listed} times; list it once.");
            }
        }

        violations.AddRange(ModuleCatalog.All
            .GroupBy(module => module.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => $"{string.Join(" and ", group.Select(module => module.GetType().Name))} share the name '{group.Key}' " +
                             "(their schema, topic and subscription name)."));

        DependencyRuleTests.AssertNoViolations(violations, "Every module is listed once in ModuleCatalog.All (rule 10).");
    }

    // Entity configurations are applied one line each in OnModelCreating (no ApplyConfigurationsFromAssembly), so a
    // forgotten line would silently fall back to EF Core conventions: wrong lengths, keys or conversions.
    [TestMethod]
    public void EntityConfigurations_InModules_AreAppliedByTheirDbContext()
    {
        var modules = SolutionAssemblies.InLayer(Layer.Module).Select(SolutionAssemblies.NameOf).ToHashSet(StringComparer.Ordinal);
        var classes = SolutionAssemblies.Architecture.Classes.Where(type => modules.Contains(type.Assembly.Name.Split(',')[0])).ToList();
        var dbContexts = classes.Where(type => type.IsAssignableTo(typeof(DbContext).FullName!)).ToList();

        var violations = classes
            .Where(type => type.ImplementedInterfaces.Any(i => i.FullName.StartsWith(typeof(IEntityTypeConfiguration<>).FullName!, StringComparison.Ordinal)))
            .Where(configuration => !dbContexts.Any(db => db.Assembly.Equals(configuration.Assembly) && db.GetTypeDependencies().Contains(configuration)))
            .Select(configuration => $"{configuration.FullName} isn't applied. Add `modelBuilder.ApplyConfiguration(new {configuration.Name}());` " +
                                     "to the module DbContext's OnModelCreating.")
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Every entity configuration is applied by its module's DbContext.");
    }

    // Hosts reach modules through the catalog only, so there is one list to keep complete, not one per host.
    [TestMethod]
    public void Hosts_ReferenceModuleProjects_Never()
    {
        var violations = SolutionAssemblies.RepositoryRoot.EnumerateDirectories("src").Single()
            .EnumerateDirectories("Hosts").Single()
            .EnumerateFiles("*.csproj", SearchOption.AllDirectories)
            .SelectMany(host => SolutionAssemblies.ModuleProjectReferences(host)
                .Select(module => $"{host.Name} references {module} directly. Remove the reference: hosts get every module " +
                                  $"through src/Modules/{SolutionAssemblies.CatalogProjectName}."))
            .ToList();

        DependencyRuleTests.AssertNoViolations(violations, "Hosts reference modules through the module catalog only (rule 10).");
    }
}
