using Aspire.Hosting.Azure;
using Azure.Core;
using Azure.Provisioning;
using Azure.Provisioning.Expressions;
using Azure.Provisioning.Primitives;

namespace Starter.AppHost.Infrastructure;

/// <summary>
/// Audit logs to the environment's Log Analytics workspace (design-observability.md): a diagnostic setting declared in
/// the resource's own module, scoped to it, so PSRule links it to the resource (Azure.*.AuditLogs, Azure.KeyVault.Logs)
/// and it deploys with the resource.
/// Gap filled: Aspire doesn't model diagnostic settings, and Azure.Provisioning.Monitor (still beta) can't scope one to
/// a resource, so <see cref="DiagnosticSetting"/> is a minimal provisioning type for
/// <c>Microsoft.Insights/diagnosticSettings</c>.
/// </summary>
internal static class AuditLogs
{
    /// <summary>Sends <paramref name="category"/> (or, with <paramref name="isGroup"/>, a category group) to Log Analytics.</summary>
    public static IResourceBuilder<T> WithAuditLogs<T, TResource>(
        this IResourceBuilder<T> resource, Telemetry telemetry, string category, bool isGroup = false)
        where T : AzureProvisioningResource
        where TResource : ProvisionableResource
    {
        ArgumentNullException.ThrowIfNull(telemetry);
        if (telemetry.Logs is not { } logs)
        {
            return resource;
        }

        return resource.ConfigureInfrastructure(infra =>
        {
            var target = infra.GetProvisionableResources().OfType<TResource>().Single();
            var setting = new DiagnosticSetting($"{target.BicepIdentifier}_audit")
            {
                Name = "audit",
                WorkspaceId = logs.GetOutput("logAnalyticsWorkspaceId").AsProvisioningParameter(infra, "logAnalyticsWorkspaceId"),
            };
            setting.Scope = new IdentifierExpression(target.BicepIdentifier);
            var log = new DiagnosticLog { Enabled = true };
            if (isGroup)
            {
                log.CategoryGroup = category;
            }
            else
            {
                log.Category = category;
            }

            setting.Logs.Add(log);
            infra.Add(setting);
        });
    }

    /// <summary><c>Microsoft.Insights/diagnosticSettings</c>, an extension resource: only what the template uses.</summary>
    private sealed class DiagnosticSetting(string bicepIdentifier)
        : ProvisionableResource(bicepIdentifier, new ResourceType("Microsoft.Insights/diagnosticSettings"), "2021-05-01-preview")
    {
        private BicepValue<string>? _name;
        private BicepValue<string>? _scope;
        private BicepValue<string>? _workspaceId;
        private BicepList<DiagnosticLog>? _logs;

        public BicepValue<string> Name
        {
            get { Initialize(); return _name!; }
            set { Initialize(); _name!.Assign(value); }
        }

        public BicepValue<string> Scope
        {
            get { Initialize(); return _scope!; }
            set { Initialize(); _scope!.Assign(value); }
        }

        public BicepValue<string> WorkspaceId
        {
            get { Initialize(); return _workspaceId!; }
            set { Initialize(); _workspaceId!.Assign(value); }
        }

        public BicepList<DiagnosticLog> Logs
        {
            get { Initialize(); return _logs!; }
        }

        protected override void DefineProvisionableProperties()
        {
            base.DefineProvisionableProperties();
            _name = DefineProperty<string>(nameof(Name), ["name"], isRequired: true);
            _scope = DefineProperty<string>(nameof(Scope), ["scope"]);
            _workspaceId = DefineProperty<string>(nameof(WorkspaceId), ["properties", "workspaceId"]);
            _logs = DefineListProperty<DiagnosticLog>(nameof(Logs), ["properties", "logs"]);
        }
    }

    private sealed class DiagnosticLog : ProvisionableConstruct
    {
        private BicepValue<string>? _category;
        private BicepValue<string>? _categoryGroup;
        private BicepValue<bool>? _enabled;

        public BicepValue<string> Category
        {
            get { Initialize(); return _category!; }
            set { Initialize(); _category!.Assign(value); }
        }

        public BicepValue<string> CategoryGroup
        {
            get { Initialize(); return _categoryGroup!; }
            set { Initialize(); _categoryGroup!.Assign(value); }
        }

        public BicepValue<bool> Enabled
        {
            get { Initialize(); return _enabled!; }
            set { Initialize(); _enabled!.Assign(value); }
        }

        protected override void DefineProvisionableProperties()
        {
            base.DefineProvisionableProperties();
            _category = DefineProperty<string>(nameof(Category), ["category"]);
            _categoryGroup = DefineProperty<string>(nameof(CategoryGroup), ["categoryGroup"]);
            _enabled = DefineProperty<bool>(nameof(Enabled), ["enabled"]);
        }
    }
}
