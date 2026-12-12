#!/usr/bin/env -S dotnet --
#:include shared/Shell.cs

using System.Diagnostics;
using System.Text.Json;

if (args.Length < 2 || args.Skip(1).Any(a => a is not ("prepare" or "extend" or "default" or "2" or "5" or "overlap" or "interrupt"))
    || (args.Length > 2 && args.Skip(1).Any(a => a is "prepare" or "extend")))
{
    Console.Error.WriteLine("dotnet eng/benchmark-sql.cs -- <scratch> {prepare | extend | [default 2 5 overlap interrupt]...}");
    return 2;
}

string[] modules = ["Billing", "Booking", "Claims", "Delivery", "Fulfilment", "Inventory", "Purchasing", "Returns", "Shipping", "Tracking"];
var repo = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
var work = Path.GetFullPath(args[0]);
var app = Path.Combine(work, "app");
Environment.SetEnvironmentVariable("DOTNET_CLI_HOME", Path.Combine(work, "cli"));
Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
Environment.SetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME", "wslc");

if (args[1] == "prepare")
{
    if (Directory.Exists(work)) throw new IOException("Use a new scratch directory.");
    Directory.CreateDirectory(app);
    var packages = Path.Combine(work, "pkg");
    Dotnet("pack", Path.Combine(repo, "template/Boring.Templates.csproj"), "-o", packages, "-v:q");
    Directory.SetCurrentDirectory(app);
    Dotnet("new", "install", Directory.GetFiles(packages, "*.nupkg").Single());
    Dotnet("new", "boring", "-n", "Bench", "-o", ".", "--sample-module", "false", "--workflows", "false", "--skip-restore");
    Dotnet("new", "install", "./templates/module");
    Insert("tests/Bench.Testing/SqlServerFixture.cs", "using var timeout =", """
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("SQL_PROBE")!, $"{Environment.ProcessId}.attempts"), "1");
        """);
    Insert("tests/Bench.Testing/ModuleApiFixture.cs", "_api = createApi", """
        var probe = Environment.GetEnvironmentVariable("SQL_PROBE")!;
        var endpoint = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Sql.ConnectionString).DataSource;
        File.WriteAllText(Path.Combine(probe, $"{Environment.ProcessId}.ready"), endpoint);
        if (Environment.GetEnvironmentVariable("SQL_PROBE_INTERRUPT") == "1")
        {
            Environment.Exit(77);
        }
        """);
    Insert("tests/Bench.Testing/ModuleApiFixture.cs", "await scope.ServiceProvider.GetRequiredService<PlatformDbContext>", """
        await scope.ServiceProvider.GetRequiredService<TContext>().Database.ExecuteSqlRawAsync(
            "CREATE TABLE dbo.BenchmarkIsolation (Id int NOT NULL PRIMARY KEY)", cancellationToken);
        File.WriteAllText(Path.Combine(probe, $"{Environment.ProcessId}.isolated"), typeof(TContext).Name);
        """);
}
else
{
    if (!File.Exists(Path.Combine(app, "Bench.slnx")) || !Directory.Exists(Path.Combine(work, "cli/.templateengine")))
        throw new InvalidOperationException("Run prepare in a new scratch directory first.");
    Directory.SetCurrentDirectory(app);
}

if (args[1] is "prepare" or "extend")
{
    if (args[1] == "extend" && Directory.GetDirectories("tests/Modules").Length != 2)
        throw new InvalidOperationException("Extend requires the initial two-module solution.");
    foreach (var name in args[1] == "prepare" ? modules[..2] : modules[2..])
    {
        Dotnet("new", "boring-module", "-n", name, "--with-example", "--allow-scripts", "yes");
        Insert("src/Modules/Bench.Modules/ModuleCatalog.cs", "    ];", $"        new Bench.{name}.{name}Module(),");
    }
    Dotnet("build", "Bench.slnx", "-warnaserror", "-v:q");
    return 0;
}

foreach (var mode in args[1..])
{
    await Measure(mode);
}
return 0;

async Task Measure(string mode)
{
    var interrupt = mode == "interrupt";
    var count = mode == "overlap" ? 2 : 1;
    var module = interrupt ? "Billing" : "*";
    var dlls = $"tests/Modules/{module}/*.IntegrationTests/bin/Debug/net11.0/*.IntegrationTests.dll";
    var moduleCount = Directory.GetDirectories("tests/Modules").Length;
    if (moduleCount is not (2 or 10)) throw new InvalidOperationException("Incomplete benchmark solution.");
    var expected = interrupt ? 1 : count * moduleCount;
    if (count == 2 && expected != 4) throw new InvalidOperationException("Run overlap before extending to ten modules.");
    var folder = Directory.CreateDirectory(Path.Combine(work, $"{mode}-{Guid.NewGuid():N}")).FullName;
    if (Containers().Length != 0) throw new InvalidOperationException("Start with an idle WSLc session.");
    Console.WriteLine($"{mode} {expected} assemblies: {folder}");
    var timer = Stopwatch.StartNew();
    var runs = Enumerable.Range(1, count).Select(i => Task.Run(() =>
    {
        string[] limit = mode is "2" or "5" ? ["--max-parallel-test-modules", mode] : [];
        var probe = Directory.CreateDirectory(Path.Combine(folder, i.ToString())).FullName;
        var result = Shell.Capture("dotnet", ["test", "--test-modules", dlls, .. limit],
            new Dictionary<string, string> { ["SQL_PROBE"] = probe, ["SQL_PROBE_INTERRUPT"] = interrupt ? "1" : "0" });
        var elapsed = timer.Elapsed.TotalSeconds;
        File.WriteAllText(Path.Combine(probe, "run.log"), result.Output);
        return (result.ExitCode, elapsed);
    })).ToArray();
    var all = Task.WhenAll(runs);
    var peak = 0d;
    var maxContainers = 0;
    var samples = 0;
    while (!all.IsCompleted)
    {
        var ids = Containers(runningOnly: true);
        maxContainers = Math.Max(maxContainers, ids.Length);
        if (ids.Length > 0)
        {
            var memory = (await Task.WhenAll(ids.Select(id => Task.Run(() => Memory(id))))).Sum();
            peak = Math.Max(peak, memory);
            File.AppendAllText(Path.Combine(folder, "samples.csv"), FormattableString.Invariant($"{timer.Elapsed.TotalSeconds:F2},{ids.Length},{memory:F1}\n"));
            samples++;
        }
        await Task.WhenAny(all, Task.Delay(1000));
    }
    var results = await all;
    var duration = results.Max(r => r.elapsed);
    while (Containers().Length > 0 && timer.Elapsed.TotalSeconds - duration < 60) await Task.Delay(1000);
    var remaining = Containers().Length;
    string[] Markers(string suffix) => Directory.GetFiles(folder, $"*.{suffix}", SearchOption.AllDirectories);
    var attempts = Markers("attempts");
    var retries = attempts.Sum(path => File.ReadAllText(path).Length - 1);
    var endpoints = Markers("ready").Select(File.ReadAllText).Distinct().Count();
    var isolated = Markers("isolated").Length;
    var exits = string.Join(',', results.Select(r => r.ExitCode));
    var summary = $"{mode} {duration:F1}s peak {peak:F0} MiB ({samples} samples) max {maxContainers} containers, " +
        $"{attempts.Length} fixtures, {retries} retries, {endpoints} endpoints, {isolated} isolated, exits {exits}, {remaining} left after {timer.Elapsed.TotalSeconds - duration:F1}s";
    Console.WriteLine(summary);
    File.WriteAllText(Path.Combine(folder, "summary.txt"), summary);
    var limitExceeded = int.TryParse(mode, out var cap) && maxContainers > cap;
    if (remaining != 0 || endpoints != expected || attempts.Length != expected || peak == 0 || limitExceeded ||
        (count == 2 && maxContainers != expected) ||
        (interrupt ? results[0].ExitCode != 77 || isolated != 0 : isolated != expected || results.Any(r => r.ExitCode != 0)))
        throw new InvalidOperationException($"Check the test logs in {folder}.");
}

static string[] Containers(bool runningOnly = false)
{
    var (exit, output) = Shell.Capture("wslc", runningOnly ? ["list", "--quiet"] : ["list", "--all", "--quiet"]);
    if (exit != 0) throw new InvalidOperationException(output);
    return output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

static double Memory(string id)
{
    var (exit, output) = Shell.Capture("wslc", ["stats", id, "--format", "json"]);
    if (exit != 0 || string.IsNullOrWhiteSpace(output)) return 0;
    using var json = JsonDocument.Parse(output);
    var used = json.RootElement.GetProperty("MemUsage").GetString()!.Split(" / ")[0];
    if (used == "0B") return 0;
    return double.Parse(used[..^3], System.Globalization.CultureInfo.InvariantCulture) *
        (used[^3..] switch { "GiB" => 1024, "MiB" => 1, "KiB" => 1d / 1024, _ => throw new FormatException(used) });
}

static void Insert(string path, string anchor, string code)
{
    var text = File.ReadAllText(path);
    var at = text.IndexOf(anchor, StringComparison.Ordinal);
    if (at < 0) throw new InvalidOperationException($"Missing {anchor} in {path}");
    var indent = text[(text.LastIndexOf('\n', at) + 1)..at];
    File.WriteAllText(path, text.Insert(at, code.ReplaceLineEndings(Environment.NewLine + indent) + Environment.NewLine + indent));
}

static void Dotnet(params string[] command)
{
    Console.WriteLine($"dotnet {string.Join(' ', command)}");
    var (exit, output) = Shell.Capture("dotnet", command);
    if (exit != 0) throw new InvalidOperationException(output);
}
