using System.CommandLine;
using System.Reflection;

var version = typeof(RootCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
Console.Out.WriteLine($"app System.CommandLine {version}");
