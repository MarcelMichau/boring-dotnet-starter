using System.Reflection;
using System.Xml.Linq;
using Architecture = ArchUnitNET.Domain.Architecture;
using ArchUnitNET.Loader;

namespace Starter.ArchitectureTests;

/// <summary>The layer each project stamps into its assembly (Directory.Build.props, <c>Starter.Layer</c> metadata).</summary>
internal enum Layer { Host, ServiceDefaults, BuildingBlock, Module, ModuleContracts }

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

    /// <summary>Assembly names of the module projects a host's project file references (used or not).</summary>
    public static IReadOnlyList<string> ModuleProjectReferences(Assembly host) =>
        ModuleProjectReferences(RepositoryRoot.EnumerateFiles($"{NameOf(host)}.csproj", SearchOption.AllDirectories).Single());

    /// <summary>Assembly names of the module projects a project file references (used or not).</summary>
    public static IReadOnlyList<string> ModuleProjectReferences(FileInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var modulesFolder = Path.Combine(RepositoryRoot.FullName, "src", "Modules") + Path.DirectorySeparatorChar;

        return [.. XDocument.Load(project.FullName).Descendants("ProjectReference")
            .Select(reference => reference.Attribute("Include")?.Value)   // an Update item adds metadata, not a reference
            .OfType<string>()
            .Select(include => Path.GetFullPath(Path.Combine(project.DirectoryName!, include.Replace('\\', Path.DirectorySeparatorChar))))
            .Where(path => path.StartsWith(modulesFolder, StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(projectName => !projectName!.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(projectName => projectName!)];
    }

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
