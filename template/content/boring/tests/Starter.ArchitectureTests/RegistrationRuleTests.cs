using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Starter.ArchitectureTests;

/// <summary>
/// Rule 10 (design-solution-layout.md) / rule 19 (design-testing.md): every module a host references is registered
/// in that host. Registration is explicit (no assembly scanning), so a forgotten line would silently leave a
/// module's endpoints, consumers or migrations out. This test fails and names the missing line.
/// </summary>
/// <remarks>
/// Gap filled: ArchUnitNET doesn't see calls made from top-level statements (the compiler-generated <c>Main</c>),
/// which is where hosts register modules. So this rule reads the host assembly's member references directly
/// with System.Reflection.Metadata.
/// </remarks>
[TestClass]
public sealed class RegistrationRuleTests
{
    [TestMethod]
    public void Hosts_ReferencedModules_AreRegistered()
    {
        var violations = new List<string>();

        foreach (var host in SolutionAssemblies.InLayer(Layer.Host))
        {
            var hostName = SolutionAssemblies.NameOf(host);
            var role = hostName[(SolutionAssemblies.RootNamespace.Length + 1)..];

            foreach (var moduleProject in SolutionAssemblies.ModuleProjectReferences(host))
            {
                var module = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, moduleProject + ".dll"));
                var entryPoint = module.GetExportedTypes()
                    .SingleOrDefault(type => type.Name.EndsWith("Module", StringComparison.Ordinal) && type.IsAbstract && type.IsSealed);
                if (entryPoint is null)
                {
                    violations.Add($"{moduleProject} has no public static *Module entry point class.");
                    continue;
                }

                var moduleName = entryPoint.Name[..^"Module".Length];
                var declared = entryPoint.GetMethods(BindingFlags.Public | BindingFlags.Static).Select(method => method.Name).ToHashSet(StringComparer.Ordinal);
                var registrations = RegistrationsFor(role, moduleName).Where(registration => declared.Contains(registration.Method)).ToList();
                if (registrations.Count == 0)
                {
                    violations.Add($"{hostName} references {moduleProject}, but {entryPoint.Name} has no registration method for it " +
                        $"({string.Join(", ", RegistrationsFor(role, moduleName).Select(registration => registration.Method))}).");
                    continue;
                }

                var called = MethodsCalledOn(host, entryPoint);
                foreach (var (method, line) in registrations.Where(registration => !called.Contains(registration.Method)))
                {
                    var verb = method.StartsWith("Map", StringComparison.Ordinal) ? "never maps its endpoints" : $"never calls {entryPoint.Name}.{method}";
                    violations.Add($"{hostName} references {moduleProject} but {verb}. Add {line} " +
                        "(the lines `dotnet new boring-module` printed).");
                }
            }
        }

        DependencyRuleTests.AssertNoViolations(violations, "Every module referenced by a host is registered in that host (rule 10).");
    }

    [TestMethod]
    public void AppHost_ReferencedModules_AreListedInModulesCs()
    {
        // The AppHost isn't loaded here (it's an Aspire app, not a library), so this reads its project file and Modules.cs.
        var name = $"{SolutionAssemblies.RootNamespace}.AppHost";
        var project = SolutionAssemblies.RepositoryRoot.EnumerateFiles($"{name}.csproj", SearchOption.AllDirectories).Single();
        var modules = File.ReadAllText(Path.Combine(project.DirectoryName!, "Modules.cs"));
        var violations = new List<string>();

        foreach (var moduleProject in SolutionAssemblies.ModuleProjectReferences(project))
        {
            var moduleName = moduleProject[(SolutionAssemblies.RootNamespace.Length + 1)..];
            foreach (var entry in new[] { $"{moduleName}Module.Messaging", $"{moduleName}Module.Jobs", $"{moduleName}Permissions.All" })
            {
                if (!modules.Contains(entry, StringComparison.Ordinal))
                {
                    violations.Add($"{name} references {moduleProject} but Modules.cs doesn't list {entry}. Add it to its list " +
                        "(the lines `dotnet new boring-module` printed).");
                }
            }
        }

        DependencyRuleTests.AssertNoViolations(violations, "Every module the AppHost references is listed in Modules.cs (rule 10).");
    }

    /// <summary>The entry-point methods a host calls for a module, and the line that calls each (only those the module declares count).</summary>
    private static IEnumerable<(string Method, string Line)> RegistrationsFor(string host, string module) => host switch
    {
        "Api" => [($"Add{module}", $"`builder.Add{module}();` to the Api's Program.cs"), ($"Map{module}", $"`api.Map{module}();` to the Api's Program.cs")],
        "Worker" =>
        [
            ($"Add{module}Worker", $"`builder.Add{module}Worker();` to the Worker's Program.cs"),
            ($"Add{module}Job", $"`foreach (var job in {module}Module.Jobs) {{ jobs[job.Name] = builder => builder.Add{module}Job(job.Name); }}` to the Worker's Jobs/WorkerJobs.cs"),
            ($"Add{module}Workflows", $"`workflows.Add{module}Workflows();` to the Worker's builder.AddWorkflows(...) in Program.cs"),
        ],
        "MigrationService" => [($"Add{module}Migrations", $"`builder.Add{module}Migrations();` to the MigrationService's Program.cs")],
        _ => [($"Add{module}", $"`builder.Add{module}();` to the {host}'s Program.cs")],
    };

    /// <summary>Names of the methods of <paramref name="type"/> that <paramref name="assembly"/> references.</summary>
    private static HashSet<string> MethodsCalledOn(Assembly assembly, Type type)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (metadata.GetString(parent.Name) == type.Name && metadata.GetString(parent.Namespace) == type.Namespace)
            {
                names.Add(metadata.GetString(member.Name));
            }
        }

        return names;
    }
}
