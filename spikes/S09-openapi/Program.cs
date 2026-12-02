using Asp.Versioning;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

const string Scheme = "Entra";
const string Scope = "api://00000000-0000-4000-8000-000000000001/Orders.Read";
const string ClientId = "00000000-0000-4000-8000-000000000002";
const string Authority = "https://login.microsoftonline.com/00000000-0000-4000-8000-000000000003/oauth2/v2.0";

var builder = WebApplication.CreateBuilder(args);
var useDefaultVersion = builder.Configuration.GetValue<bool>("UseDefaultOpenApiVersion");
builder.Services.AddApiVersioning(options =>
    {
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
        options.ReportApiVersions = true;
    })
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi(options =>
    {
        if (!useDefaultVersion)
            options.Document.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;

        options.Document.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[Scheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = new Uri($"{Authority}/authorize"),
                        TokenUrl = new Uri($"{Authority}/token"),
                        Scopes = new Dictionary<string, string> { [Scope] = "Read orders" },
                    },
                },
            };
            document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Scheme, document)] = [Scope] }];
            return Task.CompletedTask;
        });
    });

var app = builder.Build();
var v1 = new ApiVersion(1);
var v2 = new ApiVersion(2);
var api = app.NewVersionedApi("Orders");
api.MapGroup("/v{version:apiVersion}").HasApiVersion(v1)
    .MapGet("/orders", () => TypedResults.Ok(new[] { 1 })).WithSummary("List orders");
api.MapGroup("/v{version:apiVersion}").HasApiVersion(v2)
    .MapGet("/orders/current", () => TypedResults.Ok(new[] { 2 })).WithSummary("List current orders");

app.MapOpenApi().WithDocumentPerVersion();
app.MapScalarApiReference(options => options
    .AddDocument("v1")
    .AddDocument("v2")
    .AddPreferredSecuritySchemes(Scheme)
    .AddAuthorizationCodeFlow(Scheme, flow =>
    {
        flow.ClientId = ClientId;
        flow.Pkce = Pkce.Sha256;
        flow.SelectedScopes = [Scope];
    }));
app.Run();
