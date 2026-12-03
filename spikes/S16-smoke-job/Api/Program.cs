var app = WebApplication.CreateBuilder(args).Build();
app.MapGet("/health/ready", () => "ready");
// Stands in for a protected endpoint: no token, 401.
app.MapGet("/v1/orders", (HttpRequest request) => request.Headers.Authorization.Count == 0 ? Results.Unauthorized() : Results.Ok());
app.MapGet("/", (HttpContext context) => $"api; caller {context.Connection.RemoteIpAddress}; xff {context.Request.Headers["X-Forwarded-For"]}");
app.Run();
