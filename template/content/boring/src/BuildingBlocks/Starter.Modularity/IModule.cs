using Microsoft.AspNetCore.Routing;
//#if (workflows)
using Microsoft.DurableTask;
//#endif
using Microsoft.Extensions.Hosting;
using Starter.Messaging;
using Starter.Modularity.Jobs;

namespace Starter.Modularity;

public interface IModule
{
    string Name { get; }

    MessagingDescription Messaging { get; }

    IReadOnlyList<string> Permissions { get; }

    IReadOnlyList<string> UserRoles => [];

    IReadOnlyList<JobDescription> Jobs => [];

    IReadOnlyList<ExternalHttpService> ExternalServices => [];

    void AddApi(IHostApplicationBuilder builder);

    void MapApi(IEndpointRouteBuilder api);

    void AddWorker(IHostApplicationBuilder builder);

    void AddMigrations(IHostApplicationBuilder builder);
    //#if (workflows)

    void AddWorkflows(DurableTaskRegistry workflows)
    {
    }
    //#endif
}
