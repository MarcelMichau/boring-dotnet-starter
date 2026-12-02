using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Starter.Testing;

/// <summary>
/// Mints real JWTs for the API's real bearer validation (design-testing.md, layer 2): no fake auth handler. Claims
/// mirror Entra v2 access tokens: <c>oid</c>, <c>azp</c>, and <c>scp</c> (users) or <c>roles</c> (services).
/// </summary>
public static class TestTokens
{
    public const string Issuer = "starter-tests";
    public const string Audience = "starter-api-tests";
    public const string ClientAppId = "00000000-0000-0000-0000-00000000c11e";

    /// <summary>A fresh signing key per test run; the API factory trusts it through configuration.</summary>
    public static byte[] SigningKey { get; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>The configuration the API's JWT bearer handler binds (<c>Authentication:Schemes:Bearer</c>).</summary>
    public static IReadOnlyDictionary<string, string?> ApiSettings { get; } = new Dictionary<string, string?>
    {
        ["Authentication:Schemes:Bearer:ValidIssuer"] = Issuer,
        ["Authentication:Schemes:Bearer:ValidAudiences:0"] = Audience,
        ["Authentication:Schemes:Bearer:SigningKeys:0:Issuer"] = Issuer,
        ["Authentication:Schemes:Bearer:SigningKeys:0:Value"] = Convert.ToBase64String(SigningKey),
    };

    /// <summary>A delegated (user) token with the given scopes.</summary>
    public static string ForUser(string objectId, params string[] scopes) =>
        Create(objectId, [new Claim("scp", string.Join(' ', scopes))]);

    /// <summary>An app-only (service) token with the given app roles.</summary>
    public static string ForService(string objectId, params string[] roles) =>
        Create(objectId, [.. roles.Select(role => new Claim("roles", role))]);

    private static string Create(string objectId, IEnumerable<Claim> permissions)
    {
        var claims = new List<Claim> { new("oid", objectId), new("sub", objectId), new("azp", ClientAppId) };
        claims.AddRange(permissions);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(30),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(SigningKey), SecurityAlgorithms.HmacSha256),
        });
    }
}
