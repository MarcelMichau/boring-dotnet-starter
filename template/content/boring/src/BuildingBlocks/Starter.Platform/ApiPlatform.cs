using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Scalar.AspNetCore;
using Starter.Modularity;
using Starter.Modularity.Audit;
using Starter.Platform.Features;
using Starter.Platform.Idempotency;
using Starter.Modularity.Idempotency;
using Starter.Modularity.Persistence;
using Starter.Platform.Persistence;
using Starter.SharedKernel;

namespace Starter.Platform;

/// <summary>
/// Cross-cutting API setup, so Starter.Api stays a thin composition root (design-api-pipeline.md).
/// </summary>
public static class ApiPlatform
{
    /// <summary>The rate-limiter policy every module endpoint runs under.</summary>
    public const string PerCallerRateLimitPolicy = "per-caller";

    /// <summary>The first API version. A breaking change maps only that endpoint into a v2 group.</summary>
    public static readonly ApiVersion V1 = new(1);

    public static TBuilder AddApiPlatform<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        services.AddOptions<ApiOptions>().BindConfiguration(ApiOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ApiOptions>, ApiOptionsValidator>();
        services.AddHttpContextAccessor();
        services.AddCurrentActor();
        services.AddSingleton(TimeProvider.System);

        // Unexpected exceptions and bare status codes become ProblemDetails, each with the trace ID.
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions.TryAdd("traceId", Activity.Current?.TraceId.ToHexString() ?? context.HttpContext.TraceIdentifier));

        AddAuthentication(builder);
        services.AddRequiredScopeOrAppPermissionAuthorization();   // Identity.Web: scope (users) or app role (services)
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddApiVersioning(options =>
            {
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
                options.DefaultApiVersion = V1;
                options.ReportApiVersions = true;
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'VVV";
                options.SubstituteApiVersionInUrl = true;
            });

        services.AddEndpointsApiExplorer();
        services.AddOpenApiCore();
        services.AddSingleton<IAdditionalOpenApiDocumentNameResolver, ApiVersionDocumentNames>();
        services.ConfigureAll<OpenApiOptions>(ApiDocTransformers.Configure);

        builder.AddApiFeatureFlags();    // Microsoft.FeatureManagement + targeting on the caller's Entra identity
        builder.AddApplicationCache();   // HybridCache, in memory

        services.AddValidation();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, AuditTrail.JsonTypeInfoResolver);   // every module's audit endpoint
        });

        AddRateLimiting(services);
        services.AddRequestTimeouts();
        services.AddOptions<RequestTimeoutOptions>().Configure<IOptions<ApiOptions>>((timeouts, api) =>
            timeouts.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = api.Value.RequestTimeout,
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
            });

        builder.AddPlatformDatabase();
        services.AddScoped<IIdempotencyStore, SqlIdempotencyStore>();   // RequireIdempotencyKey's records, in the platform schema
        return builder;
    }

    /// <summary>
    /// The versioned route group every module maps its endpoints into (<c>IModule.MapApi</c>): <c>/v{version}</c>,
    /// an authenticated caller and the per-caller rate limit.
    /// </summary>
    public static RouteGroupBuilder MapApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.NewVersionedApi()
            .MapGroup("/v{version:apiVersion}")
            .HasApiVersion(V1)
            .RequireAuthorization()
            .RequireRateLimiting(PerCallerRateLimitPolicy);
    }

    /// <summary>
    /// Caller identity in telemetry (design-observability.md, "Caller identity on spans and logs"): <c>enduser.id</c>
    /// (the caller's <c>oid</c>), caller type and client app on the request span, and the same values as a logging
    /// scope around the rest of the pipeline, so every log line of the request carries them (as custom dimensions in
    /// Application Insights, S12). Place right after <c>UseAuthentication</c>; anonymous requests pass through.
    /// </summary>
    public static IApplicationBuilder UseCallerTelemetry(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("Starter.Caller");
        return app.Use(async (http, next) =>
        {
            if (TokenActor.From(http.User) is not { } caller)
            {
                await next(http);
                return;
            }

            var tags = CallerTags(caller);
            if (Activity.Current is { } activity)
            {
                foreach (var (key, value) in tags)
                {
                    activity.SetTag(key, value);
                }
            }

            using (logger.BeginScope(tags))
            {
                await next(http);
            }
        });
    }

    /// <summary>
    /// <c>/openapi/{version}.json</c> and Scalar at <c>/scalar/</c>, only when <c>Api:Docs:Enabled</c> (local and dev on, prod off).
    /// </summary>
    public static IEndpointRouteBuilder MapApiDocs(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        if (!endpoints.ServiceProvider.GetRequiredService<IOptions<ApiOptions>>().Value.Docs.Enabled)
        {
            return endpoints;
        }

        // AV0030 expects Asp.Versioning.OpenApi's WithDocumentPerVersion(); ApiVersionDocumentNames does that job (S09).
#pragma warning disable AV0030
        endpoints.MapOpenApi().AllowAnonymous();
#pragma warning restore AV0030
        var signIn = EntraDocsSignIn.From(endpoints.ServiceProvider);
        endpoints.MapScalarApiReference((options, context) =>
        {
            foreach (var version in endpoints.DescribeApiVersions())
            {
                options.AddDocument(version.GroupName);
            }

            if (signIn is null)
            {
                options.AddPreferredSecuritySchemes(ApiDocTransformers.BearerScheme);
                return;
            }

            // One canonical callback for every versioned docs page: the exact SPA redirect URI the docs client
            // registers (https://<api>/scalar/; TLS ends at the ingress, forwarded headers give the scheme).
            options.AddPreferredSecuritySchemes(ApiDocTransformers.OAuthScheme)
                .AddAuthorizationCodeFlow(ApiDocTransformers.OAuthScheme, flow =>
                {
                    flow.ClientId = signIn.ClientId;
                    flow.Pkce = Pkce.Sha256;
                    flow.RedirectUri = $"{context.Request.Scheme}://{context.Request.Host}/scalar/";
                });
        }).AllowAnonymous();

        return endpoints;
    }

    /// <summary>
    /// Entra ID through Microsoft.Identity.Web when <c>AzureAd:ClientId</c> is wired (dev, prod). Otherwise plain JWT
    /// bearer bound to <c>Authentication:Schemes:Bearer</c>, which is what <c>dotnet user-jwts</c> writes locally and what
    /// the tests configure. With neither configured, no token validates (fail closed).
    /// </summary>
    private static void AddAuthentication(IHostApplicationBuilder builder)
    {
        var authentication = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);
        if (!string.IsNullOrWhiteSpace(builder.Configuration["AzureAd:ClientId"]))
        {
            authentication.AddMicrosoftIdentityWebApi(builder.Configuration, "AzureAd");
        }
        else
        {
            authentication.AddJwtBearer();
        }
    }

    private static void AddRateLimiting(IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PerCallerRateLimitPolicy, http =>
            {
                var limits = http.RequestServices.GetRequiredService<IOptions<ApiOptions>>().Value.RateLimiting;
                var caller = TokenActor.From(http.User)?.Id ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetTokenBucketLimiter(caller, _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = limits.TokenLimit,
                    TokensPerPeriod = limits.TokensPerPeriod,
                    ReplenishmentPeriod = limits.ReplenishmentPeriod,
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
            options.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = http,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = "The rate limit for this caller was exceeded. Retry after the Retry-After interval.",
                        Extensions = { ["code"] = "rate-limit.exceeded" },
                    },
                });
            };
        });
    }

    private static KeyValuePair<string, object?>[] CallerTags(Actor caller) =>
    [
        new("enduser.id", caller.Id),
        new("starter.caller.type", caller.Type == ActorType.User ? "user" : "service"),
        new("starter.caller.client_app_id", caller.ClientAppId),
    ];
}
