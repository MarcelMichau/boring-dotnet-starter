using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Starter.Modularity.Jobs;

namespace Starter.Worker.Jobs;

/// <summary>The smoke test's settings, bound to <c>Smoke</c> and validated on start.</summary>
internal sealed class SmokeTestOptions
{
    public const string SectionName = "Smoke";

    /// <summary>
    /// The API's address. Locally <c>https+http://api</c> through service discovery. In Azure the AppHost sets
    /// <c>http://&lt;api&gt;</c>, the in-environment app name: dev's ingress IP allow list blocks calls to the API's
    /// environment FQDN even from inside the environment, while app-name calls skip it (S16).
    /// </summary>
    [Required]
    public Uri? ApiBaseAddress { get; set; }

    /// <summary>
    /// A protected endpoint that must answer 401 without a token. Every endpoint belongs to a module, so with no module
    /// there is none and the check is skipped (logged). With a module, use one of its GET endpoints.
    /// </summary>
    public string? ProtectedPath { get; set; }
}

[OptionsValidator]
internal sealed partial class SmokeTestOptionsValidator : IValidateOptions<SmokeTestOptions>;

/// <summary>
/// The in-environment smoke test (design-environments.md): <c>/health/ready</c> answers 200 and a protected endpoint
/// answers 401 without a token. It runs after each deploy and every 5 minutes as the <c>smoke-test</c> Container Apps
/// Job; a failed execution raises an alert (phase 6). It calls no protected endpoint with a token: assigning app roles
/// to its identity would need a broader Graph permission (design-api-pipeline.md).
/// </summary>
internal sealed partial class SmokeTest(HttpClient http, IOptions<SmokeTestOptions> options, ILogger<SmokeTest> logger) : IJob
{
    public const string Name = "smoke-test";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var passed = await CheckAsync(Extensions.HealthReadyPath, HttpStatusCode.OK, cancellationToken);
        if (string.IsNullOrEmpty(options.Value.ProtectedPath))
        {
            LogNoProtectedPath(logger);
        }
        else
        {
            passed &= await CheckAsync(options.Value.ProtectedPath, HttpStatusCode.Unauthorized, cancellationToken);
        }

        LogResult(logger, passed ? "passed" : "failed");
        return passed ? 0 : 1;
    }

    private async Task<bool> CheckAsync(string path, HttpStatusCode expected, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
            var passed = response.StatusCode == expected;
            LogCheck(logger, path, (int)response.StatusCode, (int)expected, passed ? "passed" : "failed");
            return passed;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogCheckError(logger, exception, path);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Smoke check GET {Path}: {Status}, expected {Expected}: {Outcome}.")]
    private static partial void LogCheck(ILogger logger, string path, int status, int expected, string outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "Smoke check GET {Path} failed.")]
    private static partial void LogCheckError(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Smoke:ProtectedPath is empty, so the 401-without-token check was skipped. Set it to a module's GET endpoint.")]
    private static partial void LogNoProtectedPath(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Smoke test {Outcome}.")]
    private static partial void LogResult(ILogger logger, string outcome);
}

internal static class SmokeTestRegistration
{
    /// <summary>
    /// The smoke test with its typed HTTP client. Dev's API scales to zero, so the first request after idle waits for
    /// a replica to start: the client gets longer timeouts and more retries than the standard resilience defaults.
    /// </summary>
    public static IHostApplicationBuilder AddSmokeTest(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<SmokeTestOptions>().BindConfiguration(SmokeTestOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<SmokeTestOptions>, SmokeTestOptionsValidator>();
        builder.Services.AddHttpClient<SmokeTest>((provider, client) =>
            client.BaseAddress = provider.GetRequiredService<IOptions<SmokeTestOptions>>().Value.ApiBaseAddress);
        builder.Services.Configure<HttpStandardResilienceOptions>($"{nameof(SmokeTest)}-standard", resilience =>
        {
            resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
            resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(90);   // at least twice the attempt timeout
            resilience.Retry.MaxRetryAttempts = 6;
            resilience.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(3);
        });
        builder.Services.AddKeyedScoped<IJob>(SmokeTest.Name, (provider, _) => provider.GetRequiredService<SmokeTest>());
        return builder;
    }
}
