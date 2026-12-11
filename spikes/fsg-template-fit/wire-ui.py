#!/usr/bin/env python3
"""Attach FSG's client and Foundry adapter to a freshly generated HTTP slice."""
from hashlib import sha256
import json
from pathlib import Path
import shutil
import subprocess
import sys

source, app = map(lambda path: Path(path).resolve(), sys.argv[1:])
overlay = Path(__file__).with_name("ui")
module = app / "src/Modules/Surveys/SurveyFit.Surveys"
fsg = source / "src/server/FakeSurveyGenerator.Application"
client = app / "client"
client.mkdir()
archive = subprocess.check_output(["git", "-C", str(source), "archive", "HEAD", "src/client/ui"])
subprocess.run(["tar", "-x", "--strip-components=3", "-C", str(client)], input=archive, check=True)

def replace(path, old, new):
    content = path.read_text(encoding="utf-8-sig")
    if content.count(old) != 1:
        raise SystemExit(f"Unexpected source in {path}: {old}")
    path.write_text(content.replace(old, new))

analysis = module / "Analysis"
analysis.mkdir()
for path in (fsg / "Infrastructure/SurveyAnalysis").glob("*.cs"):
    content = path.read_text(encoding="utf-8-sig")
    content = content.replace("FakeSurveyGenerator.Application.Infrastructure.SurveyAnalysis", "SurveyFit.Surveys.Analysis")
    content = content.replace("using FakeSurveyGenerator.Application.Features.Surveys;", "using SurveyFit.Surveys.Features;")
    content = content.replace("using CSharpFunctionalExtensions;\n", "").replace("using FakeSurveyGenerator.Application.Shared.Errors;\n", "")
    content = content.replace("Result<SurveyAnalysisModel, Error>", "AnalysisResult").replace("return new Error(", "return new AnalysisFailure(")
    # Provider response bodies can contain user-entered survey text.
    content = content.replace('HTTP status {StatusCode}: {ResponseBody}",\n                    (int)response.StatusCode,\n                    responseBody', 'HTTP status {StatusCode}",\n                    (int)response.StatusCode')
    if path.name == "DecisionSurveySemanticAnalyzer.cs":
        # Keep provider logging compatible with the generated solution's analyzers.
        content = content.replace("sealed class DecisionSurveySemanticAnalyzer", "sealed partial class DecisionSurveySemanticAnalyzer")
        logs = [
            ("Warning", "ProviderStatus", "Survey analysis returned HTTP status {StatusCode}", "int statusCode", "(int)response.StatusCode"),
            ("Error", "CredentialFailed", "Could not obtain an Azure credential for survey analysis.", "Exception exception", "exception"),
            ("Warning", "TimedOut", "Survey analysis timed out.", "", ""),
            ("Error", "RequestFailed", "Survey analysis request failed.", "Exception exception", "exception"),
            ("Error", "MalformedResponse", "Survey analysis returned malformed JSON.", "Exception exception", "exception"),
        ]
        for level, name, message, parameters, arguments in logs:
            if name == "ProviderStatus":
                old = f'_logger.Log{level}(\n                    "{message}",\n                    {arguments});'
            elif parameters:
                old = f'_logger.Log{level}({arguments}, "{message}");'
            else:
                old = f'_logger.Log{level}("{message}");'
            content = content.replace(old, f"Log{name}({arguments});")
            declaration = f'    [LoggerMessage(Level = LogLevel.{level}, Message = "{message}")]\n    private partial void Log{name}({parameters});\n\n'
            content = content.replace("    private static Dictionary<string, SystemOneQuestion> BuildQuestions", declaration + "    private static Dictionary<string, SystemOneQuestion> BuildQuestions")
    if path.name == "SurveyAnalysisConfigurationExtensions.cs":
        # Binding the entire resilience type touches experimental retry-budget APIs
        # in the .NET 11 configuration source generator. Use FSG's fixed defaults.
        content = content.replace('    private const string ResilienceSectionName = $"{SurveyAnalysisOptions.SectionName}:Resilience";\n\n', "")
        start = content.index("                    builder.Configuration.GetSection(ResilienceSectionName)")
        end = content.index("                    options.Retry.DisableForUnsafeHttpMethods();", start)
        content = content[:start] + content[end:]
        content = content.replace("using Microsoft.Extensions.Configuration;\n", "")
        content = content.replace(
            "            var surveyAnalysisSection = builder.Configuration.GetSection(SurveyAnalysisOptions.SectionName);\n"
            "            builder.Services.Configure<SurveyAnalysisOptions>(surveyAnalysisSection);",
            "            builder.Services.AddSingleton<IValidateOptions<SurveyAnalysisOptions>, SurveyAnalysisOptionsValidator>();\n"
            "            builder.Services.AddOptions<SurveyAnalysisOptions>()\n"
            "                .BindConfiguration(SurveyAnalysisOptions.SectionName).ValidateOnStart();",
        )
    if path.name == "SurveyAnalysisOptions.cs":
        content = "using System.ComponentModel.DataAnnotations;\nusing Microsoft.Extensions.Options;\n\n" + content
        content = content.replace("    public string? Endpoint", "    [Url]\n    public string? Endpoint")
        content = content.replace("    public string Deployment", "    [Required]\n    public string Deployment")
        content += "\n[OptionsValidator]\ninternal sealed partial class SurveyAnalysisOptionsValidator : IValidateOptions<SurveyAnalysisOptions>;\n"
    (analysis / path.name).write_text(content)

models = (fsg / "Features/Surveys/AnalyzeSurveyCommand.cs").read_text(encoding="utf-8-sig")
models = models[models.index("public sealed record SurveyAnalysisWarningModel"):models.index("[UsedImplicitly]")]
models = models.replace("public ", "internal ", 3).replace("    internal required", "    public required")
models = models.replace("public sealed record SurveyAnalysisModel", "internal sealed record SurveyAnalysisModel")
models = models.replace("public interface ISurveySemanticAnalyzer", "internal interface ISurveySemanticAnalyzer")
models = models.replace("Result<SurveyAnalysisModel, Error>", "AnalysisResult")
(analysis / "AnalysisModels.cs").write_text("""using System.ComponentModel.DataAnnotations;
using SurveyFit.Surveys.Features;

namespace SurveyFit.Surveys.Analysis;

internal sealed record AnalyzeSurveyCommand(
    [Required, StringLength(250)] string SurveyTopic,
    [Required, StringLength(250)] string RespondentType,
    [Required, MinLength(1), MaxLength(20)] SurveyOptionRequest[] SurveyOptions);
internal sealed record AnalysisFailure(string Code, string Message);
internal union AnalysisResult(SurveyAnalysisModel, AnalysisFailure);

""" + models)

replace(module / "SurveyFit.Surveys.csproj", '<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />',
        '<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />\n    <PackageReference Include="Azure.Identity" />\n    <PackageReference Include="Microsoft.Extensions.Http.Resilience" />')
replace(module / "SurveysModule.cs", "        builder.Services.AddScoped<SurveyHandlers>();",
        "        builder.Services.AddScoped<SurveyHandlers>();\n        builder.AddSurveyAnalysisConfiguration();")
replace(module / "SurveysModule.cs", "using SurveyFit.Surveys.Features;",
        "using SurveyFit.Surveys.Features;\nusing SurveyFit.Surveys.Analysis;")

replace(module / "Features/SurveyEndpoints.cs", "using Microsoft.AspNetCore.Http;",
        "using Microsoft.AspNetCore.Http;\nusing SurveyFit.Surveys.Analysis;")
replace(module / "Features/SurveyEndpoints.cs", '        module.MapGet("/{id:int}"', '''        module.MapPost("/analyze", async Task<IResult> (AnalyzeSurveyCommand request, ISurveySemanticAnalyzer analyzer, CancellationToken ct) =>
                await analyzer.AnalyzeAsync(request, ct) switch
                {
                    SurveyAnalysisModel response => TypedResults.Ok(response),
                    AnalysisFailure error => TypedResults.Problem(statusCode: 503, title: "Survey analysis unavailable",
                        detail: error.Message, extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
                })
            .WithName("AnalyzeSurvey").RequirePermission(SurveysPermissions.Write)
            .RequireIdempotencyKey()
            .Produces<SurveyAnalysisModel>().ProducesValidationProblem().ProducesProblem(503)
            // Allow analysis more than the API default, within the SQL idempotency lease.
            .WithRequestTimeout(TimeSpan.FromSeconds(58));
        module.MapGet("/{id:int}"''')

replace(module / "Features/SurveyModels.cs", "using System.Text.Json;", "using System.Text.Json;\nusing SurveyFit.Surveys.Analysis;")
replace(module / "Features/SurveyModels.cs", "[JsonSerializable(typeof(RegisterRequest))]", """[JsonSerializable(typeof(AnalyzeSurveyCommand))]
[JsonSerializable(typeof(SurveyAnalysisModel))]
[JsonSerializable(typeof(RegisterRequest))]""")
replace(module / "Imported/Domain/Surveys/Survey.cs", "        Owner = owner", "        CreatedOn = createdAt;\n        Owner = owner")
replace(module / "Imported/Domain/Surveys/Survey.cs", "    public User Owner", "    public DateTimeOffset CreatedOn { get; private set; }\n    public User Owner")
replace(module / "Features/SurveyModels.cs", "string RespondentType, SurveyOptionResponse[] SurveyOptions)", "string RespondentType, DateTimeOffset CreatedOn, SurveyOptionResponse[] SurveyOptions)")
replace(module / "Features/SurveyModels.cs", "survey.RespondentType.Value,", "survey.RespondentType.Value, survey.CreatedOn,")
replace(module / "Features/SurveyHandlers.cs", ".OrderBy(survey => survey.Id)", ".OrderByDescending(survey => survey.CreatedOn).ThenByDescending(survey => survey.Id)")
manifest_path = module / "Imported/manifest.json"
manifest = json.loads(manifest_path.read_text())
for item in manifest["files"]:
    relative = Path(item["path"]).relative_to("src/server/FakeSurveyGenerator.Application")
    item["importedSha256"] = sha256((module / "Imported" / relative).read_bytes()).hexdigest()
manifest["persistenceAdaptation"] += ", original survey creation timestamp exposed to the UI"
manifest_path.write_text(json.dumps(manifest, indent=2) + "\n")

shutil.copytree(overlay / "client", client, dirs_exist_ok=True)
replace(client / "src/hooks/useApiClient.ts", 'import type { paths }', 'import { starterTransport } from "../api/starterTransport";\nimport type { paths }')
replace(client / "src/hooks/useApiClient.ts", "const { getAccessTokenSilently } = useAuth0();", "const { getAccessTokenSilently, user } = useAuth0();")
replace(client / "src/hooks/useApiClient.ts", "baseUrl: window.location.origin", "baseUrl: window.location.origin, fetch: starterTransport(user)")
replace(client / "src/hooks/useApiClient.ts", "[getAccessTokenSilently]", "[getAccessTokenSilently, user]")
replace(client / "src/components/VersionInfo.tsx", 'import { useQuery } from "@tanstack/react-query";', '')
replace(client / "src/components/VersionInfo.tsx", 'import { ApiError } from "../api/ApiError";', '')
replace(client / "src/components/VersionInfo.tsx", 'import { publicClient } from "../api/publicClient";', '')
path = client / "src/components/VersionInfo.tsx"
content = path.read_text()
start = content.index("\tconst version")
path.write_text(content[:start] + '''\treturn <span className={badge}>UI Version: {import.meta.env.VITE_APP_VERSION}</span>;
};
export default VersionInfo;
''')
replace(client / "vite.config.ts", '"/api": {', '"/v1": {')
replace(client / "vite.config.ts", "\t\t// Listen on IPv4 loopback only: the Tailscale Service forwards to 127.0.0.1, and\n\t\t// \"localhost\" may resolve to ::1. Allow Tailscale hostnames (docs/running-on-a-tailnet.md).",
        "\t\t// Keep the spike and its API proxy on loopback.")
replace(client / "vite.config.ts", "allowedHosts: [\".ts.net\"],", "strictPort: true,")

replace(client / "src/main.tsx", 'import { ApiQueryProvider }', 'import { SpikeIdentity } from "./api/SpikeIdentity";\nimport { ApiQueryProvider }')
replace(client / "src/main.tsx", "\t\t<Auth0Provider", """        {import.meta.env.DEV && window.__surveyFitSession ? (
            <SpikeIdentity session={window.__surveyFitSession}>
                <ApiQueryProvider><App /></ApiQueryProvider>
            </SpikeIdentity>
        ) : (
        <Auth0Provider""")
replace(client / "src/main.tsx", "\t\t</Auth0Provider>", "\t\t</Auth0Provider>\n        )}")
replace(module / "SurveyFit.Surveys.csproj", '<InternalsVisibleTo Include="$(AssemblyName).Tests" />',
        '<InternalsVisibleTo Include="$(AssemblyName).Tests" />\n    <InternalsVisibleTo Include="SurveyFit.UiSpike" />')
shutil.copytree(overlay / "host", app / "tests/SurveyFit.UiSpike")
