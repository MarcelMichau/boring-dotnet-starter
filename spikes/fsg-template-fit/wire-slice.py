#!/usr/bin/env python3
"""Wire the imported FSG domain into template persistence; only edits generated output."""
import hashlib
import json
from pathlib import Path
import shutil
import sys

app = Path(sys.argv[1]).resolve()
module = app / "src/Modules/Surveys/SurveyFit.Surveys"
imported = module / "Imported"
base = imported / "Domain/Shared/SeedWork/AuditableEntity.cs"
if " : Entity" not in base.read_text():
    raise SystemExit("Wire the HTTP slice only once, after a fresh domain import")
base.write_text('''using SurveyFit.SharedKernel;

namespace SurveyFit.Surveys.Imported.Domain.Shared.SeedWork;

// The template owns audit history and rowversion; keep FSG's integer domain IDs.
internal abstract class AuditableEntity : AggregateRoot
{
    public int Id { get; private set; }
    protected void AddDomainEvent(DomainEvents.IDomainEvent domainEvent) => Raise(domainEvent);
}
''')
event_interface = imported / "DomainEvents/IDomainEvent.cs"
event_interface.write_text(event_interface.read_text().replace("interface IDomainEvent", "interface IDomainEvent : SurveyFit.SharedKernel.IDomainEvent"))
for relative in ["Domain/Surveys/SurveyCreatedDomainEvent.cs", "DomainEvents/DomainEvent.cs"]:
    path = imported / relative
    content = path.read_text().replace("    public Guid Id", '    public string AuditAction => "surveys.survey.created";\n    public Guid Id')
    path.write_text(content)
for relative, properties in {
    "Domain/Users/User.cs": ["DisplayName", "EmailAddress", "ExternalUserId"],
    "Domain/Surveys/Survey.cs": ["Topic", "RespondentType"],
    "Domain/Surveys/SurveyOption.cs": ["OptionText"],
}.items():
    path = imported / relative
    content = "using SurveyFit.SharedKernel;\n" + path.read_text()
    for property_name in properties:
        content = content.replace(f"    public NonEmptyString {property_name}", f"    [PersonalData]\n    public NonEmptyString {property_name}")
    path.write_text(content)
manifest_path = imported / "manifest.json"
manifest = json.loads(manifest_path.read_text())
for item in manifest["files"]:
    relative = Path(item["path"]).relative_to("src/server/FakeSurveyGenerator.Application")
    item["importedSha256"] = hashlib.sha256((imported / relative).read_bytes()).hexdigest()
manifest["persistenceAdaptation"] = "Template AggregateRoot/events, integer IDs, and personal-data classification"
manifest_path.write_text(json.dumps(manifest, indent=2) + "\n")

context = module / "Persistence/SurveysDbContext.cs"
content = context.read_text().replace("using Microsoft.EntityFrameworkCore;", "using Microsoft.EntityFrameworkCore;\nusing SurveyFit.Surveys.Imported.Domain.Surveys;\nusing SurveyFit.Surveys.Imported.Domain.Users;\nusing SurveyFit.Surveys.Imported.Domain.Shared;")
content = content.replace("    public DbSet<AuditEntry>", "    public DbSet<Survey> Surveys => Set<Survey>();\n    public DbSet<User> Users => Set<User>();\n\n    public DbSet<AuditEntry>")
content = content.replace("protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>\n        configurationBuilder.AddModuleConventions();", "protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)\n    {\n        configurationBuilder.AddModuleConventions();\n        configurationBuilder.Properties<NonEmptyString>().HaveConversion<NonEmptyStringConverter>();\n    }")
if "modelBuilder.MapAggregateRowVersions();" in content:
    content = content.replace(
        "        modelBuilder.MapAggregateRowVersions();",
        "        modelBuilder.ApplyConfiguration(new SurveyMapping());\n"
        "        modelBuilder.ApplyConfiguration(new UserMapping());\n"
        "        modelBuilder.MapAggregateRowVersions();",
    )
context.write_text(content)
entry = module / "SurveysModule.cs"
content = entry.read_text().replace("using Microsoft.AspNetCore.Builder;", "using Microsoft.AspNetCore.Builder;\nusing SurveyFit.Surveys.Features;\nusing SurveyFit.Surveys.Imported.Domain.Surveys;\nusing SurveyFit.Surveys.Contracts.IntegrationEvents;")
content = content.replace("        AddCore(builder);\n    }", "        AddCore(builder);\n        builder.Services.AddScoped<SurveyHandlers>();\n        builder.Services.AddValidation();\n        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, SurveyJsonContext.Default));\n    }", 1)
content = content.replace("        GetSurveysAuditEndpoint.Map(module);", "        GetSurveysAuditEndpoint.Map(module);\n        SurveyEndpoints.Map(module);")
publication = "PublishedIntegrationEvent.For(SurveyIntegrationEventsJsonContext.Default.SurveyCreatedV1)"
empty_publications = "Publications: []"
if empty_publications in content:
    content = content.replace(empty_publications, f"Publications: [{publication}]")
    legacy_registration = ""
else:
    legacy_registration = "        builder.Services.AddIntegrationEvent(SurveyIntegrationEventsJsonContext.Default.SurveyCreatedV1);\n"
db_registration = "        builder.AddModuleDbContext<SurveysDbContext>(SurveysDbContext.Schema);\n"
content = content.replace(
    db_registration + "    }",
    db_registration + legacy_registration +
    "        builder.Services.AddDomainEventHandler<SurveyCreatedDomainEvent, SurveyCreatedPublisher>();\n    }",
)
entry.write_text(content)
shutil.copytree(Path(__file__).with_name("slice"), app, dirs_exist_ok=True)
fixture = app / "tests/Modules/Surveys/SurveyFit.Surveys.IntegrationTests/SurveysApi.cs"
content = fixture.read_text()
position = content.rfind("}")
content = content[:position] + '''    internal static async Task<T> QueryAsync<T>(Func<SurveysDbContext, Task<T>> query)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<SurveysDbContext>());
    }
''' + content[position:]
fixture.write_text(content)
# The generic matrix assumes any permitted scope/role is sufficient for access;
# user-owned resources additionally require registration and reject app-only callers.
authorization = app / "tests/Modules/Surveys/SurveyFit.Surveys.IntegrationTests/AuditAndAuthorizationTests.cs"
authorization.write_text(authorization.read_text().replace('"/surveys/", Ct', '"/surveys/audit", Ct'))
print("Wired Survey/User aggregates, endpoints, SQL mappings, outbox publisher and integration tests")
