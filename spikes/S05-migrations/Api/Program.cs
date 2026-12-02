using Microsoft.Data.SqlClient;

// S05 API: refuses to start unless the database is at the schema version this build expects.
var builder = WebApplication.CreateBuilder(args);
builder.AddSqlServerClient("app-db");
var app = builder.Build();
var expected = int.Parse(app.Configuration["ExpectedVersion"] ?? "1");

int? found;
await using (var scope = app.Services.CreateAsyncScope())
{
    var connection = scope.ServiceProvider.GetRequiredService<SqlConnection>();
    await connection.OpenAsync();
    await using var command = connection.CreateCommand();
    command.CommandText = "SELECT Version FROM dbo.SchemaVersion WHERE Id = 1";
    found = (int?)await command.ExecuteScalarAsync();
}
Console.WriteLine($"S05-API start expected={expected} found={found} at={DateTimeOffset.UtcNow:O}");
if (found != expected) throw new InvalidOperationException($"Schema version {found} but this build needs {expected}.");

app.MapGet("/", () => new { expectedVersion = expected, schemaVersion = found });
app.Run();
