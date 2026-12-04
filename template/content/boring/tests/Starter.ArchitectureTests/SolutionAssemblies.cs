using System.Reflection;
using System.Xml.Linq;
using Architecture = ArchUnitNET.Domain.Architecture;
using ArchUnitNET.Loader;

namespace Starter.ArchitectureTests;

/// <summary>The layer each project stamps into its assembly (Directory.Build.props, <c>Starter.Layer</c> metadata).</summary>
internal enum Layer { Host, ServiceDefaults, BuildingBlock, Platform, Module, ModuleContracts, ModuleCatalog }

/// <summary>
/// Loads the solution's assemblies from the test output folder and classifies them by layer.
/// The layer comes from the folder a project lives in, so the rules need no naming conventions.
/// </summary>
internal static class SolutionAssemblies
{
    public const string RootNamespace = "Starter";

    private static readonly Lazy<IReadOnlyDictionary<Assembly, Layer>> s_layers = new(LoadLayers);
    private static readonly Lazy<Architecture> s_architecture = new(() =>
        new ArchLoader().LoadAssemblies([.. s_layers.Value.Keys]).Build());

    public static IReadOnlyDictionary<Assembly, Layer> Layers => s_layers.Value;

    public static Architecture Architecture => s_architecture.Value;

    public static IEnumerable<Assembly> InLayer(Layer layer) =>
        Layers.Where(pair => pair.Value == layer).Select(pair => pair.Key).OrderBy(a => a.GetName().Name, StringComparer.Ordinal);

    public static Layer? LayerOf(AssemblyName name) =>
        Layers.FirstOrDefault(pair => AssemblyName.ReferenceMatchesDefinition(pair.Key.GetName(), name)).Key is { } match
            ? Layers[match]
            : null;

    public static string NameOf(Assembly assembly) => assembly.GetName().Name!;

    /// <summary>The repository root (the folder holding the .slnx), for rules that read project files.</summary>
    public static DirectoryInfo RepositoryRoot { get; } = FindRepositoryRoot();

    /// <summary>The module catalog's project name (<c>src/Modules/Starter.Modules</c>), which isn't a module.</summary>
    public static string CatalogProjectName { get; } = $"{RootNamespace}.Modules";

    /// <summary>The module whose entry point lives in <paramref name="moduleAssembly"/>, as listed in the catalog.</summary>
    public static Starter.Modularity.IModule? ModuleIn(Assembly moduleAssembly) =>
        Starter.Modules.ModuleCatalog.All.FirstOrDefault(module => module.GetType().Assembly == moduleAssembly);

    /// <summary>The module projects (implementation, not .Contracts) the .slnx lists: paths relative to the repository root.</summary>
    public static IReadOnlyList<string> ModuleProjectsInSolution() =>
        [.. XDocument.Load(RepositoryRoot.EnumerateFiles("*.slnx").Single().FullName).Descendants("Project")
            .Select(project => project.Attribute("Path")?.Value.Replace('\\', '/'))
            .OfType<string>()
            .Where(IsModuleProject)];

    /// <summary>The module projects (implementation, not .Contracts) a project file references: paths relative to the repository root.</summary>
    public static IReadOnlyList<string> ModuleProjectReferences(FileInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return [.. XDocument.Load(project.FullName).Descendants("ProjectReference")
            .Select(reference => reference.Attribute("Include")?.Value)   // an Update item adds metadata, not a reference
            .OfType<string>()
            .Select(include => Path.GetRelativePath(RepositoryRoot.FullName,
                Path.GetFullPath(Path.Combine(project.DirectoryName!, include.Replace('\\', Path.DirectorySeparatorChar)))).Replace('\\', '/'))
            .Where(IsModuleProject)];
    }

    private static bool IsModuleProject(string path) =>
        path.StartsWith("src/Modules/", StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileNameWithoutExtension(path).EndsWith(".Contracts", StringComparison.Ordinal)
        && Path.GetFileNameWithoutExtension(path) != CatalogProjectName;

    private static Dictionary<Assembly, Layer> LoadLayers()
    {
        var layers = new Dictionary<Assembly, Layer>();
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, $"{RootNamespace}.*.dll"))
        {
            var assembly = Assembly.LoadFrom(file);
            var layer = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attribute => attribute.Key == "Starter.Layer")?.Value;
            if (layer is not null && Enum.TryParse<Layer>(layer, out var parsed))
            {
                layers[assembly] = parsed;
            }
        }

        return layers;
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.EnumerateFiles("*.slnx").Any())
            {
                return directory;
            }
        }

        throw new InvalidOperationException($"No .slnx found above {AppContext.BaseDirectory}.");
    }
}
