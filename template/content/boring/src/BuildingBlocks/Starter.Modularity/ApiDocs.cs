using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Starter.Modularity.Idempotency;

namespace Starter.Modularity;

/// <summary>
/// One OpenAPI document per API version group (v1, v2, ...), named from Asp.Versioning's API Explorer, so runtime and
/// build-time generation agree (S09: replaces Asp.Versioning.OpenApi, which still needs OpenAPI.NET 2.x).
/// </summary>
internal sealed class ApiVersionDocumentNames(IApiVersionDescriptionProvider versions) : IAdditionalOpenApiDocumentNameResolver
{
    public IEnumerable<string> ResolveDocumentNames() => versions.ApiVersionDescriptions.Select(version => version.GroupName);
}

/// <summary>Document and operation transformers: security, and the headers our endpoint filters require.</summary>
internal static class ApiDocTransformers
{
    public const string SecurityScheme = "Bearer";

    public static void Configure(OpenApiOptions options)
    {
        // Locally and in tests callers paste a bearer token (dotnet user-jwts). The Entra authorization-code + PKCE
        // scheme for Scalar needs the Entra app registration outputs and arrives with them (phase 3, S04/S09).
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[SecurityScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Entra ID access token (dotnet user-jwts locally). Users need the scope, services the app role (<permission>.All).",
            };
            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;

            if (metadata.OfType<RequiredPermissionMetadata>().LastOrDefault() is { } permission)
            {
                operation.Security ??= [];
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(SecurityScheme, context.Document)] = [permission.Scope, permission.AppRole],
                });
            }

            if (metadata.OfType<RequiresIdempotencyKey>().Any())
            {
                AddHeader(operation, IdempotencyEndpoints.HeaderName, "Client-generated unique key (e.g. a UUID). A retry with the same key and body replays the first response.");
            }

            if (metadata.OfType<RequiresIfMatch>().Any())
            {
                AddHeader(operation, IfMatch.HeaderName, "The ETag from the last read of this resource.");
            }

            return Task.CompletedTask;
        });
    }

    private static void AddHeader(OpenApiOperation operation, string name, string description)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = true,
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        });
    }
}
