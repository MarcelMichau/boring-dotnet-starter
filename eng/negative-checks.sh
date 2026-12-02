#!/usr/bin/env bash
# Proves the skeleton's guard rails fail when violated. Run against a generated solution (or template/content/boring).
# Each check makes a temporary change, shows the failure, and restores the files. Usage: negative-checks.sh <solution dir> <root namespace>
set -u
S="${1:?solution dir}"; NS="${2:?root namespace, e.g. Acme.Shop}"
cd "$S"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
first_error() { grep -E " error [A-Z]+[0-9]+" | sed -E 's#^.*(error [A-Z]+[0-9]+: [^[]*).*#\1#' | sort -u | head -3; }

echo "### 1. Banned API (DateTime.UtcNow) in a building block"
f="src/BuildingBlocks/$NS.SharedKernel/Probe.cs"
printf 'namespace %s.SharedKernel;\ninternal static class Probe { public static System.DateTime Now() => System.DateTime.UtcNow; }\n' "$NS" > "$f"
dotnet build "src/BuildingBlocks/$NS.SharedKernel" 2>&1 | first_error
rm -f "$f"

echo "### 2. IsDevelopment() outside a host"
f="src/BuildingBlocks/$NS.Modularity/Probe.cs"
printf 'using Microsoft.Extensions.Hosting;\nnamespace %s.Modularity;\ninternal static class Probe { public static bool Dev(IHostEnvironment e) => e.IsDevelopment(); }\n' "$NS" > "$f"
dotnet build "src/BuildingBlocks/$NS.Modularity" 2>&1 | first_error
rm -f "$f"
echo "--- IsDevelopment() in a host is allowed"
f="src/Hosts/$NS.Api/Probe.cs"
printf 'namespace %s.Api;\ninternal static class Probe { public static bool Dev(IHostEnvironment e) => e.IsDevelopment(); }\n' "$NS" > "$f"
dotnet build "src/Hosts/$NS.Api" 2>&1 | grep -E "Build succeeded|error" | head -2
rm -f "$f"

echo "### 3. Logging without [LoggerMessage] (CA1848)"
f="src/BuildingBlocks/$NS.Modularity/Probe.cs"
printf 'using Microsoft.Extensions.Logging;\nnamespace %s.Modularity;\ninternal static class Probe { public static void Log(ILogger l) => l.LogInformation("hello"); }\n' "$NS" > "$f"
dotnet build "src/BuildingBlocks/$NS.Modularity" 2>&1 | first_error
rm -f "$f"

echo "### 4. A module referenced by the Api but not registered (rule 10), then registered"
m="src/Modules/Probe/$NS.Probe"
mkdir -p "$m"
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /></ItemGroup>\n</Project>\n' > "$m/$NS.Probe.csproj"
printf 'using Microsoft.Extensions.Hosting;\nnamespace %s.Probe;\npublic static class ProbeModule\n{\n    public static TBuilder AddProbe<TBuilder>(this TBuilder b) where TBuilder : IHostApplicationBuilder => b;\n    public static Microsoft.AspNetCore.Routing.IEndpointRouteBuilder MapProbe(this Microsoft.AspNetCore.Routing.IEndpointRouteBuilder e) => e;\n}\ninternal sealed class ProbeService;\n' "$NS" > "$m/ProbeModule.cs"
cp "src/Hosts/$NS.Api/$NS.Api.csproj" /tmp/api.csproj.bak; cp "src/Hosts/$NS.Api/Program.cs" /tmp/program.cs.bak
dotnet reference add "$m/$NS.Probe.csproj" --project "src/Hosts/$NS.Api/$NS.Api.csproj" >/dev/null
dotnet test 2>&1 | grep -E "failed Hosts_|references .*never calls|Test run summary|total:|failed:" | head -6
echo "--- after adding builder.AddProbe(); only"
sed -i "s#^// builder.AddOrders();#builder.AddProbe();#" "src/Hosts/$NS.Api/Program.cs"
sed -i "1i using $NS.Probe;" "src/Hosts/$NS.Api/Program.cs"
dotnet test 2>&1 | grep -E "never maps|Test run summary|failed:" | head -3
echo "--- after also adding api.MapProbe();"
sed -i "s#^// api.MapOrders();#api.MapProbe();#" "src/Hosts/$NS.Api/Program.cs"
dotnet test 2>&1 | grep -E "Test run summary|total:|failed:" | head -3
echo "### 5. A public non-entry-point type in a module (rule 6)"
sed -i 's/^internal sealed class ProbeService;/public sealed class ProbeService;/' "$m/ProbeModule.cs"
dotnet test 2>&1 | grep -E "failed ModuleTypes|ProbeService|failed:" | head -4
cp /tmp/api.csproj.bak "src/Hosts/$NS.Api/$NS.Api.csproj"; cp /tmp/program.cs.bak "src/Hosts/$NS.Api/Program.cs"
rm -rf src/Modules/Probe /tmp/api.csproj.bak /tmp/program.cs.bak
dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"
