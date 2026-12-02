using Starter.AppHost;
using Starter.AppHost.Infrastructure;

var builder = DistributedApplication.CreateBuilder(args);
var profile = EnvironmentProfile.From(builder.Environment);

// TODO(phase 3): Networking, Identity (Entra Bicep), Data, Messaging, Caching, Configuration and Observability
// from the S01-S05 spike code; each is an Add* extension in Infrastructure/ that takes the profile.
//#if (workflows)
builder.AddWorkflows(profile);
//#endif

builder.AddCompute(profile);

builder.Build().Run();
