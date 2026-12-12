#!/usr/bin/env bash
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

echo "### 4. A module in the solution but not in the module catalog (rule 10), then referenced, then listed"
m="src/Modules/Probe/$NS.Probe"
catalog="src/Modules/$NS.Modules"
mkdir -p "$m"
cp "$NS.slnx" /tmp/slnx.bak; cp "$catalog/$NS.Modules.csproj" /tmp/catalog.csproj.bak; cp "$catalog/ModuleCatalog.cs" /tmp/catalog.cs.bak
cp "src/Hosts/$NS.Api/$NS.Api.csproj" /tmp/api.csproj.bak
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup>\n    <FrameworkReference Include="Microsoft.AspNetCore.App" />\n    <ProjectReference Include="../../../BuildingBlocks/%s.Modularity/%s.Modularity.csproj" />\n  </ItemGroup>\n</Project>\n' "$NS" "$NS" > "$m/$NS.Probe.csproj"
printf 'using Microsoft.AspNetCore.Routing;\nusing Microsoft.Extensions.Hosting;\nusing %s.Messaging;\nusing %s.Modularity;\nnamespace %s.Probe;\npublic sealed class ProbeModule : IModule\n{\n    public string Name => "probe";\n    public MessagingDescription Messaging { get; } = new("probe", [], []);\n    public IReadOnlyList<string> Permissions => [];\n    public void AddApi(IHostApplicationBuilder builder) { }\n    public void MapApi(IEndpointRouteBuilder api) { }\n    public void AddWorker(IHostApplicationBuilder builder) { }\n    public void AddMigrations(IHostApplicationBuilder builder) { }\n}\ninternal sealed class ProbeService;\n' "$NS" "$NS" "$NS" > "$m/ProbeModule.cs"
dotnet sln "$NS.slnx" add --include-references false "$m/$NS.Probe.csproj" >/dev/null
arch_test() { dotnet test --project "tests/$NS.ArchitectureTests" 2>&1; }
arch_test | grep -E "failed ModuleProjects|isn't referenced by the module catalog|failed:" | head -3
echo "--- after referencing it from the catalog only"
dotnet reference add "$m/$NS.Probe.csproj" --project "$catalog/$NS.Modules.csproj" >/dev/null
arch_test | grep -E "failed ModuleCatalog|isn't in ModuleCatalog.All|failed:" | head -3
echo "--- after also listing it in ModuleCatalog.All (registration passes; the probe still has no audit endpoint, rule 12)"
sed -i "/^    \[$/a\        new $NS.Probe.ProbeModule()," "$catalog/ModuleCatalog.cs"
arch_test | grep -E "^failed |no GET .../audit|total:|failed:" | head -4
echo "### 5. A public non-entry-point type in a module (rule 6)"
sed -i 's/^internal sealed class ProbeService;/public sealed class ProbeService;/' "$m/ProbeModule.cs"
arch_test | grep -E "failed ModuleTypes|ProbeService|failed:" | head -4
echo "### 5b. A host referencing a module directly (rule 10)"
dotnet reference add "$m/$NS.Probe.csproj" --project "src/Hosts/$NS.Api/$NS.Api.csproj" >/dev/null
arch_test | grep -E "failed Hosts_ReferenceModuleProjects|references src/Modules/Probe|failed:" | head -3
cp /tmp/slnx.bak "$NS.slnx"; cp /tmp/catalog.csproj.bak "$catalog/$NS.Modules.csproj"; cp /tmp/catalog.cs.bak "$catalog/ModuleCatalog.cs"
cp /tmp/api.csproj.bak "src/Hosts/$NS.Api/$NS.Api.csproj"
rm -rf src/Modules/Probe /tmp/slnx.bak /tmp/catalog.csproj.bak /tmp/catalog.cs.bak /tmp/api.csproj.bak
dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"

o="src/Modules/Orders/$NS.Orders"
if [ -d "$o" ]; then
  echo "### 6. EF Core used from the Orders Domain namespace (rule 5)"
  printf 'namespace %s.Orders.Domain;
internal static class Probe { public static Microsoft.EntityFrameworkCore.DbContext? Context { get; set; } }
' "$NS" > "$o/Domain/Probe.cs"
  arch_test | grep -E "failed DomainTypes|Probe|total:|failed:" | head -4
  rm -f "$o/Domain/Probe.cs"

  echo "### 7. Endpoints without a permission (rule 8), a create without Idempotency-Key (rule 9), a state change without If-Match (rule 10)"
  cp "$o/OrdersModule.cs" /tmp/ordersmodule.cs.bak
  cat > /tmp/probe-endpoints.txt <<'PROBE'
        orders.MapGet("/probe", () => "no permission");
        orders.MapPost("/probe", () => "no idempotency key").RequirePermission(OrdersPermissions.Write);
        orders.MapPost("/{id:guid}/probe", (Guid id) => "no if-match").RequirePermission(OrdersPermissions.Write);
PROBE
  sed -i '/^        GetOrderAuditEndpoint.Map(orders);/r /tmp/probe-endpoints.txt' "$o/OrdersModule.cs"
  rm -f /tmp/probe-endpoints.txt
  grep -qx "using $NS.Modularity;" "$o/OrdersModule.cs" || sed -i "1i using $NS.Modularity;" "$o/OrdersModule.cs"
  arch_test | grep -E "^failed (Endpoints_|CreateEndpoints|StateChanges)|declares no permission|without \.Require|total:|failed:" | head -8
  cp /tmp/ordersmodule.cs.bak "$o/OrdersModule.cs"; rm -f /tmp/ordersmodule.cs.bak

  echo "### 7b. An audit endpoint without a user role (rule 12), then a user role the module doesn't declare (rule 12a)"
  a="$o/Features/GetOrderAudit/GetOrderAuditEndpoint.cs"
  cp "$a" /tmp/orderaudit.cs.bak
  sed -i 's/.RequirePermission(OrdersPermissions.AuditRead, OrdersRoles.Auditor)/.RequirePermission(OrdersPermissions.AuditRead)/' "$a"
  arch_test | grep -E "^failed Modules_ExposeAnAuditEndpoint|requires no user role|failed:" | head -3
  echo "--- with an undeclared role"
  sed -i 's/.RequirePermission(OrdersPermissions.AuditRead)/.RequirePermission(OrdersPermissions.AuditRead, "Orders.Probe")/' "$a"
  arch_test | grep -E "^failed UserRoles_|doesn't list in IModule.UserRoles|failed:" | head -3
  cp /tmp/orderaudit.cs.bak "$a"; rm -f /tmp/orderaudit.cs.bak

  echo "### 8. An integration event handler with no subscription declaring it (rule 13)"
  cp "$o/OrdersModule.cs" /tmp/ordersmodule.cs.bak
  sed -i 's#Consumers: \[IntegrationEventConsumer.For<OrderPlacedV1, OrderPlacedConsumer, OrdersDbContext>()\]#Consumers: []#' "$o/OrdersModule.cs"
  arch_test | grep -E "failed MessagingDeclarations|without a handler|failed:" | head -3
  cp /tmp/ordersmodule.cs.bak "$o/OrdersModule.cs"; rm -f /tmp/ordersmodule.cs.bak

  echo "### 9. An options class without ValidateOnStart (rule 15)"
  cp "$o/OrdersModule.cs" /tmp/ordersmodule.cs.bak
  sed -i '/AddOptionsWithValidateOnStart<OrdersOptions, OrdersOptionsValidator>()/c\
        builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<OrdersOptions>, OrdersOptionsValidator>();\
        builder.Services.AddOptions<OrdersOptions>()' "$o/OrdersModule.cs"
  arch_test | grep -E "failed OptionsClasses|not validated on start|failed:" | head -3
  cp /tmp/ordersmodule.cs.bak "$o/OrdersModule.cs"; rm -f /tmp/ordersmodule.cs.bak

  echo "### 10. A feature flag past its RemoveBy date (rule 16)"
  cp "$o/OrdersFeatures.cs" /tmp/ordersfeatures.cs.bak
  sed -i 's/RemoveBy = "[0-9-]*"/RemoveBy = "2020-01-31"/' "$o/OrdersFeatures.cs"
  arch_test | grep -E "failed FeatureFlags|due for removal|failed:" | head -3
  cp /tmp/ordersfeatures.cs.bak "$o/OrdersFeatures.cs"; rm -f /tmp/ordersfeatures.cs.bak
  dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"
fi

echo "### 11. A shared setting also set in a host's appsettings (shared vs host keys)"
w="src/Hosts/$NS.Worker/appsettings.Dev.json"
cp "$w" /tmp/worker-dev.json.bak
printf '{\n  "AzureMonitor": { "SamplingRatio": 0.5 }\n}\n' > "$w"
arch_test | grep -E "failed SharedSettings_|AzureMonitor:SamplingRatio is in|failed:" | head -3
cp /tmp/worker-dev.json.bak "$w"; rm -f /tmp/worker-dev.json.bak

echo "### 12. A runtime setting in appsettings.Prod.json (runtime settings come only from App Configuration in Azure)"
a="src/Hosts/$NS.Api/appsettings.Prod.json"
cp "$a" /tmp/api-prod.json.bak
printf '{\n  "Runtime": { "Probe": { "Limit": 5 } }\n}\n' > "$a"
arch_test | grep -E "failed RuntimeSettings_|sets Runtime:Probe:Limit|failed:" | head -3

echo "### 13. An invalid value in appsettings.Prod.json (Api/Prod startup test)"
printf '{\n  "Api": { "RequestTimeout": "00:10:00" }\n}\n' > "$a"
arch_test | grep -E "failed Host_AzureEnvironmentSettings|RequestTimeout|failed:" | head -3
cp /tmp/api-prod.json.bak "$a"; rm -f /tmp/api-prod.json.bak

echo "### 14. A runtime options class read through IOptions<T> and never registered with AddRuntimeOptions"
f="src/BuildingBlocks/$NS.Modularity/Probe.cs"
printf 'using Microsoft.Extensions.Options;\nnamespace %s.Modularity;\ninternal sealed class ProbeRuntimeOptions { public int Limit { get; set; } }\ninternal sealed class ProbeReader(IOptions<ProbeRuntimeOptions> options) { public int Limit => options.Value.Limit; }\n' "$NS" > "$f"
arch_test | grep -E "failed RuntimeOptions_|ProbeRuntimeOptions is not registered|takes IOptions|failed:" | head -4
rm -f "$f"
dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"

contract_test() { dotnet test --project "tests/$NS.ContractTests" 2>&1; }
echo "### 15. An API change without updating openapi/v1.json (OpenAPI drift)"
cp openapi/v1.json /tmp/openapi.json.bak
sed -i '0,/"version": "1.0.0"/s//"version": "0.9.0"/' openapi/v1.json
contract_test | grep -E "failed OpenApi|differs from the committed|failed:" | head -3
cp /tmp/openapi.json.bak openapi/v1.json; rm -f /tmp/openapi.json.bak

if [ -d "src/Modules/Orders" ]; then
  echo "### 16. A breaking change to a published integration event (a property removed)"
  e="src/Modules/Orders/$NS.Orders.Contracts/IntegrationEvents/OrderPlacedV1.cs"
  cp "$e" /tmp/orderplaced.cs.bak
  sed -i 's/decimal Total,/[property: System.Text.Json.Serialization.JsonIgnore] decimal Total,/' "$e"
  contract_test | grep -E "failed Schemas_|total was removed|failed:" | head -4
  echo "--- the snapshot update refuses it too"
  UPDATE_SNAPSHOTS=1 contract_test | grep -E "Not updating" | head -1 | cut -c1-160
  cp /tmp/orderplaced.cs.bak "$e"; rm -f /tmp/orderplaced.cs.bak
  git checkout -- contracts 2>/dev/null || true
  dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"
fi

echo "### 17. A meter outside the root namespace (rule 18, names)"
f="src/BuildingBlocks/$NS.Messaging/Probe.cs"
printf 'namespace %s.Messaging;\ninternal static class Probe { internal static readonly System.Diagnostics.Metrics.Meter Meter = new("Probe.Metrics"); }\n' "$NS" > "$f"
arch_test | grep -E "failed TelemetryNames_|Probe.Metrics|failed:" | head -3
rm -f "$f"
dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"

if [ -d "src/Modules/Orders" ]; then
  echo "### 18. A high-cardinality metric tag (rule 18, tags: an outbox row ID on starter.outbox.relayed)"
  r="src/BuildingBlocks/$NS.Messaging/OutboxRelay.cs"
  cp "$r" /tmp/relay.cs.bak
  sed -i 's/{ "module", module }, { "subject", subject.Key }/{ "module", module }, { "subject", subject.Key }, { "message.id", subject.First().Id.ToString() }/' "$r"
  dotnet test --project "tests/Modules/Orders/$NS.Orders.IntegrationTests" 2>&1 | grep -E "rule 18|message.id|failed:" | head -3
  cp /tmp/relay.cs.bak "$r"; rm -f /tmp/relay.cs.bak
  dotnet build -v q >/dev/null 2>&1; echo "restored; build exit $?"
fi

echo "### 19. A pre-authorized client with a scope no module declares (aspire publish fails)"
Entra__Environments__Prod__PreAuthorizedClients__0__AppId=11111111-2222-3333-4444-555555555555 Entra__Environments__Prod__PreAuthorizedClients__0__Scopes__0=Probe.Read \
  dotnet aspire publish --environment prod --output-path /tmp/negative-publish --non-interactive 2>&1 | grep -oE "Entra:Environments:Prod:PreAuthorizedClients entry [^(]*" | head -1
rm -rf /tmp/negative-publish
