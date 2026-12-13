using Acme.Shop.Billing.Contracts;
using Acme.Shop.Billing.Domain;
using Acme.Shop.Billing.Persistence;
using Acme.Shop.Modularity;
using Acme.Shop.Modularity.Idempotency;
using Acme.Shop.Modularity.Jobs;
using Acme.Shop.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Acme.Shop.Billing;

public sealed partial class BillingModule
{
    public IReadOnlyList<ExternalHttpService> ExternalServices =>
        [new("rates", UseInApi: true, RequiresSecrets: true), new("labels", UseInApi: true)];

    public IReadOnlyList<JobDescription> Jobs =>
        [JobDescription.For<RefreshRates>("refresh-rates", "0 4 * * *", JobAccess.None, AddRates, externalServices: ["rates"])];

    private static void AddRates(IHostApplicationBuilder builder)
    {
        var authenticated = builder.Configuration.GetValue<bool>("ExternalSecrets:Enabled");
        builder.Services.AddOptions<RateOptions>().BindConfiguration(RateOptions.SectionName)
            .Validate(options => !authenticated || !string.IsNullOrWhiteSpace(options.ApiKey), "Rates:ApiKey is required.")
            .ValidateOnStart();
        builder.Services.AddOptions<RateBudget>().BindConfiguration(RateOptions.SectionName)
            .Validate(options => options.Retries is 1 or 2, "Rates:Retries must be 1 or 2.")
            .ValidateOnStart();
        builder.Services.AddHttpClient<IRates, Rates>("rates", (services, http) =>
        {
            http.BaseAddress = new Uri("https+http://rates");
            if (services.GetRequiredService<IOptions<RateOptions>>().Value.ApiKey is { Length: > 0 } key)
            {
                http.DefaultRequestHeaders.Add("X-Api-Key", key);
            }
        }).ConfigureStandardBudget((services, options) =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(5);
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(2);
            options.Retry.MaxRetryAttempts = services.GetRequiredService<IOptions<RateBudget>>().Value.Retries;
            options.Retry.Delay = TimeSpan.FromMilliseconds(200);
        });
    }

    private static void MapRates(RouteGroupBuilder module)
    {
        module.MapGet("/rates/{countryCode:length(2)}/{year:int:range(2000,2100)}/{station:length(3)}",
            (string countryCode, int year, string station) => TypedResults.Ok($"{countryCode}-{year}-{station}"))
            .WithName("GetBillingRate").RequirePermission(BillingPermissions.Read);

        module.MapPost("/rates", async Task<IResult> (IRates rates, BillingDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
        {
            if (await rates.TodayAsync(ct) is not { } rate)
            {
                return new UnavailableError("rates.offline", "Rates temporarily unavailable.", TimeSpan.FromSeconds(3)).ToProblem(http.Response);
            }

            var item = BillingItem.Create($"rate-{rate}-{Guid.NewGuid():N}", clock.GetUtcNow());
            db.Items.Add(item);
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(item.Name);
        }).RequirePermission(BillingPermissions.Write).RequireIdempotencyKey().Produces<string>().ProducesProblem(503);
    }
}

internal sealed class RateOptions
{
    public const string SectionName = "Rates";
    public string? ApiKey { get; set; }
}

internal sealed class RateBudget
{
    public int Retries { get; set; } = 1;
}

internal interface IRates
{
    Task<string?> TodayAsync(CancellationToken ct);
}

internal sealed class Rates(HttpClient http, HybridCache cache) : IRates
{
    public async Task<string?> TodayAsync(CancellationToken ct)
    {
        try
        {
            return await cache.GetOrCreateAsync("billing:daily-rate", async token =>
                await http.GetStringAsync(new Uri("today", UriKind.Relative), token),
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(5) }, cancellationToken: ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or TimeoutRejectedException or BrokenCircuitException or OperationCanceledException)
        {
            return null;
        }
    }
}

internal sealed class RefreshRates(IRates rates) : IJob
{
    public async Task<int> RunAsync(CancellationToken cancellationToken) =>
        await rates.TodayAsync(cancellationToken) is not null && await rates.TodayAsync(cancellationToken) is not null ? 0 : 1;
}
