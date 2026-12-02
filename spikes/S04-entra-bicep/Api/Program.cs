using System.Security.Claims;
using Microsoft.Identity.Web;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAuthentication().AddMicrosoftIdentityWebApi(builder.Configuration, "AzureAd");
builder.Services.AddAuthorization();
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", (IConfiguration config) => new
{
    tenantId = config["AzureAd:TenantId"],
    clientId = config["AzureAd:ClientId"],
    audience = config["AzureAd:Audience"],
    docsClientId = config["DocsClientId"],
});

app.MapGet("/secure", (ClaimsPrincipal user) => new
{
    aud = user.FindFirstValue("aud"),
    azp = user.FindFirstValue("azp"),
    ver = user.FindFirstValue("ver"),
}).RequireAuthorization();

app.Run();
