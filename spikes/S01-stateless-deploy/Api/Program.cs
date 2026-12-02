using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);
builder.AddSqlServerClient("spike-db");
var environment = builder.Configuration["SpikeEnvironment"];
var marker = builder.Configuration["SpikeMarker"];
var app = builder.Build();

app.MapGet("/", async (SqlConnection connection, CancellationToken token) =>
{
    await connection.OpenAsync(token);
    if (marker is not "verify")
    {
        await using var seed = connection.CreateCommand();
        seed.CommandText = """
            IF OBJECT_ID('dbo.SpikeMarker', 'U') IS NULL
                CREATE TABLE dbo.SpikeMarker (Id int PRIMARY KEY, Value varchar(32) NOT NULL);
            IF NOT EXISTS (SELECT 1 FROM dbo.SpikeMarker WHERE Id = 1)
                INSERT INTO dbo.SpikeMarker VALUES (1, @marker);
            """;
        seed.Parameters.AddWithValue("@marker", marker);
        await seed.ExecuteNonQueryAsync(token);
    }

    await using var query = connection.CreateCommand();
    query.CommandText = "SELECT Value FROM dbo.SpikeMarker WHERE Id = 1";
    return Results.Ok(new { environment, configuredMarker = marker, marker = await query.ExecuteScalarAsync(token) });
});

app.Run();
