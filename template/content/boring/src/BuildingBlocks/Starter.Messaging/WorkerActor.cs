using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Starter.SharedKernel;

namespace Starter.Messaging;

/// <summary>
/// The Worker as an actor (design-audit.md, "Actors"): its managed identity's object ID in Azure (<c>Messaging:ActorId</c>,
/// set by the AppHost), the host's application name locally. Message handling and workflow activities act as the
/// Worker on behalf of the person whose request started the work.
/// </summary>
public static class WorkerActor
{
    public static Actor OnBehalfOf(IServiceProvider services, string? initiatedBy)
    {
        ArgumentNullException.ThrowIfNull(services);
        var configured = services.GetService<IOptions<MessagingOptions>>()?.Value.ActorId;
        var id = string.IsNullOrWhiteSpace(configured) ? services.GetRequiredService<IHostEnvironment>().ApplicationName : configured;
        return new Actor(id, ActorType.Service, OnBehalfOfId: initiatedBy);
    }
}
