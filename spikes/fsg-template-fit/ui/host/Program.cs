using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SurveyFit.Modularity.Idempotency;
using SurveyFit.Platform.Idempotency;
using SurveyFit.Surveys.Analysis;
using SurveyFit.Surveys.Contracts;
using SurveyFit.Surveys.Persistence;
using SurveyFit.Testing;

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
var ct = timeout.Token;
var clientDirectory = Path.GetFullPath(args[0]);
var apiDirectory = Path.GetFullPath(Path.Combine(clientDirectory, "../src/Hosts/SurveyFit.Api"));
var nativeSql = args.Contains("--sql", StringComparer.Ordinal);
await using var sql = nativeSql ? await SqlServerFixture.StartAsync<SurveyFit.TestAppHost.TestAppHost>(ct) : null;
var settings = new Dictionary<string, string?>(sql?.Settings ?? new Dictionary<string, string?>())
{
    ["ConnectionStrings:app-db"] = sql?.ConnectionString ?? "Server=127.0.0.1,1;Database=unused;Integrated Security=true",
    ["SurveyAnalysis:Endpoint"] = "https://foundry.invalid",
};
await using var api = new ApiFactory(settings).WithWebHostBuilder(builder =>
{
    builder.UseContentRoot(apiDirectory);
    builder.ConfigureServices(services =>
    {
        services.AddSingleton<ISurveyAnalysisTokenProvider, FixtureToken>();
        services.AddHttpClient(nameof(ISurveySemanticAnalyzer)).ConfigurePrimaryHttpMessageHandler(() => new FixtureSystemOne());
        if (!nativeSql)
        {
            services.AddScoped<IIdempotencyStore, SingleRequestStore>();
        }
    });
});
api.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
using var http = api.CreateClient();
if (nativeSql)
{
    await using var scope = api.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.MigrateAsync(ct);
    await scope.ServiceProvider.GetRequiredService<SurveysDbContext>().Database.MigrateAsync(ct);
}

var subject = ApiFactory.NewObjectId();
var start = new ProcessStartInfo("node") { WorkingDirectory = clientDirectory, UseShellExecute = false };
start.ArgumentList.Add("smoke.mjs");
start.Environment["VITE_APP_VERSION"] = "survey-fit-spike";
start.Environment["API_HTTP"] = http.BaseAddress!.ToString();
start.Environment["FSG_SPIKE_TOKEN"] = TestTokens.ForUser(subject, SurveysPermissions.Read, SurveysPermissions.Write);
start.Environment["FSG_SPIKE_READ_ONLY_TOKEN"] = TestTokens.ForUser(subject, SurveysPermissions.Read);
start.Environment["FSG_SPIKE_OTHER_TOKEN"] = TestTokens.ForUser(ApiFactory.NewObjectId(), SurveysPermissions.Read, SurveysPermissions.Write);
start.Environment["FSG_SPIKE_SUBJECT"] = subject;
start.Environment["FSG_SPIKE_SQL"] = nativeSql ? "1" : "0";
using var browser = Process.Start(start) ?? throw new InvalidOperationException("Could not start the browser smoke check.");
try
{
    await browser.WaitForExitAsync(ct);
}
finally
{
    if (!browser.HasExited) browser.Kill(entireProcessTree: true);
}
return browser.ExitCode;

file sealed class FixtureToken : ISurveyAnalysisTokenProvider
{
    public ValueTask<string> GetTokenAsync(CancellationToken cancellationToken) => ValueTask.FromResult("fixture-token");
}

// Lets the real Analyze endpoint execute on hosts without SQL. CRUD is intercepted in the browser in this mode.
file sealed class SingleRequestStore : IIdempotencyStore
{
    public Task<IdempotencyClaim> BeginAsync(string callerId, string key, string requestHash, CancellationToken cancellationToken)
        => Task.FromResult(new IdempotencyClaim(true, requestHash, null));
    public Task CompleteAsync(IdempotentResponse response) => Task.CompletedTask;
    public Task AbandonAsync() => Task.CompletedTask;
}

file sealed class FixtureSystemOne : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsoluteUri != "https://foundry.invalid/providers/microsoft/v1/systemone" ||
            request.Method != HttpMethod.Post || request.Headers.Authorization?.Parameter != "fixture-token" ||
            request.Content?.Headers.ContentLength is not > 0)
        {
            throw new InvalidOperationException("Unexpected SystemOne URL, authentication or payload encoding.");
        }

        using var document = JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var payload = document.RootElement;
        var survey = payload.GetProperty("state").GetProperty("survey");
        if (payload.GetProperty("model").GetString() != "decision-1" || survey.GetProperty("options").GetArrayLength() != 2)
        {
            throw new InvalidOperationException("Unexpected deployment or survey payload.");
        }
        if (survey.GetProperty("topic").GetString() == "Provider unavailable")
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
        var answers = payload.GetProperty("questions").EnumerateObject().ToDictionary(
            question => question.Name,
            question => question.Name == "response_shape"
                ? (object)new { choice = "single_choice", confidence = 0.97 }
                : new { noul = question.Name == "leading" ? 0.93 : 0.5 });

        if (!answers.ContainsKey("duplicate_0_1"))
        {
            throw new InvalidOperationException("SystemOne request lost the pairwise check.");
        }
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { answers }) };
    }
}
