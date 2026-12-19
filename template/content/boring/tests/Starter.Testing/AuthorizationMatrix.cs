using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Starter.Modularity;

namespace Starter.Testing;

public static class AuthorizationMatrix
{
    public static Task<IReadOnlyList<string>> RunAsync(ApiFactory api, string routePrefix, CancellationToken cancellationToken) =>
        RunAsync(api, routePrefix, arrangeAuthorizedCaller: null, cancellationToken);

    public static async Task<IReadOnlyList<string>> RunAsync(
        ApiFactory api, string routePrefix, Func<TestCaller, CancellationToken, Task<TestCaller>>? arrangeAuthorizedCaller, CancellationToken cancellationToken,
        Func<RouteEndpoint, IReadOnlyDictionary<string, string>?>? routeValues = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(routePrefix);
        var endpoints = ProtectedEndpoints(api)
            .Where(candidate => candidate.Endpoint.RoutePattern.RawText!.Contains(routePrefix, StringComparison.Ordinal))
            .ToList();
        return endpoints.Count == 0
            ? [$"No endpoints with a permission under '{routePrefix}'."]
            : await RunScenariosAsync(api, endpoints, Scenarios, arrangeAuthorizedCaller, routeValues, cancellationToken);
    }

    public static Task<IReadOnlyList<string>> RunDenialsAsync(ApiFactory api, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(api);
        return RunScenariosAsync(api, ProtectedEndpoints(api), Denials, arrangeAuthorizedCaller: null, routeValues: null, cancellationToken);
    }

    private sealed record ProtectedEndpoint(RouteEndpoint Endpoint, RequiredPermissionMetadata Permission);

    private static List<ProtectedEndpoint> ProtectedEndpoints(ApiFactory api) =>
    [
        .. api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>() is { } permission
                ? new ProtectedEndpoint(endpoint, permission)
                : null)
            .OfType<ProtectedEndpoint>(),
    ];

    private static async Task<IReadOnlyList<string>> RunScenariosAsync(
        ApiFactory api, List<ProtectedEndpoint> endpoints, Func<RequiredPermissionMetadata, IEnumerable<Scenario>> scenarios,
        Func<TestCaller, CancellationToken, Task<TestCaller>>? arrangeAuthorizedCaller,
        Func<RouteEndpoint, IReadOnlyDictionary<string, string>?>? routeValues, CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        foreach (var (endpoint, permission) in endpoints)
        {
            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single();
            var path = PathFor(endpoint, api.Services, routeValues?.Invoke(endpoint));

            foreach (var scenario in scenarios(permission))
            {
                var caller = scenario.Caller;
                if (scenario.Allowed && arrangeAuthorizedCaller is not null)
                {
                    caller = await arrangeAuthorizedCaller(caller!, cancellationToken);
                }

                using var client = caller is null ? api.CreateClient() : api.CreateClient(caller);
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "POST" or "PUT" or "PATCH")
                {
                    request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                using var response = await client.SendAsync(request, cancellationToken);
                var denial = caller is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
                var ok = scenario.Allowed
                    ? response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    : response.StatusCode == denial;
                if (!ok)
                {
                    var expected = scenario.Allowed ? "not 401 or 403" : ((int)denial).ToString(CultureInfo.InvariantCulture);
                    failures.Add($"{method} {path} as {caller?.ToString() ?? "no token"}: {(int)response.StatusCode}, expected {expected}");
                }
            }
        }

        return failures;
    }

    private sealed record Scenario(TestCaller? Caller, bool Allowed = false);

    private static IEnumerable<Scenario> Scenarios(RequiredPermissionMetadata permission)
    {
        yield return new(Caller: null);
        yield return new(TestCaller.User("Unrelated.Permission"));
        yield return new(TestCaller.Service(permission.Scope));
        if (permission.UserRole is { } userRole)
        {
            yield return new(TestCaller.User(permission.Scope));
            yield return new(TestCaller.User("Unrelated.Permission") with { UserRoles = [userRole] });
            yield return new(TestCaller.User(permission.Scope) with { UserRoles = [userRole] }, Allowed: true);
        }
        else
        {
            yield return new(TestCaller.User(permission.Scope), Allowed: true);
        }

        yield return new(TestCaller.Service(permission.AppRole), Allowed: !permission.DelegatedOnly);
    }

    private static IEnumerable<Scenario> Denials(RequiredPermissionMetadata permission) =>
        Scenarios(permission).Where(scenario => !scenario.Allowed);

    public static string PathFor(RouteEndpoint endpoint, IServiceProvider services,
        IReadOnlyDictionary<string, string>? samples = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(services);
        var constraints = services.GetRequiredService<IInlineConstraintResolver>();
        var values = new RouteValueDictionary();
        if (AuthorizationRouteSamples.For(endpoint) is { } shared)
        {
            foreach (var (name, value) in shared)
            {
                values.Add(name, value);
            }
        }

        if (samples is not null)
        {
            foreach (var (name, value) in samples)
            {
                values[name] = value;
            }
        }

        return "/" + string.Join("/", endpoint.RoutePattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternParameterPart { Name: "version" } => "1",
            RoutePatternParameterPart parameter => Uri.EscapeDataString(ValueFor(parameter, constraints, values, endpoint.RoutePattern.RawText)),
            _ => "",
        }))));
    }

    private static string ValueFor(RoutePatternParameterPart parameter, IInlineConstraintResolver resolver, RouteValueDictionary values, string? route)
    {
        var constraints = parameter.ParameterPolicies
            .Select(policy => policy.ParameterPolicy as IRouteConstraint ?? (policy.Content is { } content ? resolver.ResolveConstraint(content) : null))
            .OfType<IRouteConstraint>()
            .ToList();
        string[] candidates = values[parameter.Name] is string sample
            ? [sample]
            : [Guid.NewGuid().ToString(), "1", "7", "1000000", "true", "2026-01-01", "a"];
        foreach (var candidate in candidates)
        {
            values[parameter.Name] = candidate;
            if (candidate.Length > 0 && constraints.All(constraint =>
                constraint.Match(null, null, parameter.Name, values, RouteDirection.IncomingRequest)))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"No sample value satisfies '{parameter.Name}' in '{route}'. Check the endpoint's .WithName(...) and its entry in AuthorizationRouteSamples.cs, or an explicit routeValues override.");
    }
}
