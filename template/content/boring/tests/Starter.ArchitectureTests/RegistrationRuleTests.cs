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
            var isApi = hostName == $"{SolutionAssemblies.RootNamespace}.Api";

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
                var called = MethodsCalledOn(host, entryPoint);

                if (!called.Any(name => name.StartsWith("Add", StringComparison.Ordinal)))
                {
                    violations.Add($"{hostName} references {moduleProject} but never calls {entryPoint.Name}.Add*. " +
                        $"Add its registration line to {hostName}'s Program.cs, e.g. `builder.Add{moduleName}();` " +
                        "(the lines `dotnet new boring-module` printed).");
                }

                if (isApi && !called.Any(name => name.StartsWith("Map", StringComparison.Ordinal)))
                {
                    violations.Add($"{hostName} references {moduleProject} but never maps its endpoints. " +
                        $"Add `api.Map{moduleName}();` to {hostName}'s Program.cs.");
                }
            }
        }

        DependencyRuleTests.AssertNoViolations(violations, "Every module referenced by a host is registered in that host (rule 10).");
    }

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
