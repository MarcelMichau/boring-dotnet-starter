using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Data.SqlClient;

// S05 stand-in for Starter.MigrationService: applies "schema version" TargetVersion, then exits.
// FailMigration=true simulates a broken migration (non-zero exit, job execution Failed).
var builder = Host.CreateApplicationBuilder(args);
builder.AddSqlServerClient("app-db");
using var host = builder.Build();

var target = int.Parse(builder.Configuration["TargetVersion"] ?? "1");
var fail = builder.Configuration["FailMigration"] == "true";
var connection = host.Services.GetRequiredService<SqlConnection>();
await connection.OpenAsync();

await using (var command = connection.CreateCommand())
{
    command.CommandText = """
        IF OBJECT_ID('dbo.SchemaVersion', 'U') IS NULL
            CREATE TABLE dbo.SchemaVersion (Id int PRIMARY KEY, Version int NOT NULL, AppliedAt datetime2 NOT NULL);
        """;
    await command.ExecuteNonQueryAsync();
}

Console.WriteLine($"S05-MIGRATION start target={target} fail={fail} at={DateTimeOffset.UtcNow:O}");
await Task.Delay(TimeSpan.FromSeconds(45)); // long enough to show the rollout waits for us

if (fail)
{
    Console.WriteLine("S05-MIGRATION failing on purpose");
    return 1;
}

await using (var command = connection.CreateCommand())
{
    command.CommandText = """
        MERGE dbo.SchemaVersion AS t USING (SELECT 1 AS Id) AS s ON t.Id = s.Id
        WHEN MATCHED THEN UPDATE SET Version = @v, AppliedAt = SYSUTCDATETIME()
        WHEN NOT MATCHED THEN INSERT (Id, Version, AppliedAt) VALUES (1, @v, SYSUTCDATETIME());
        """;
    command.Parameters.AddWithValue("@v", target);
    await command.ExecuteNonQueryAsync();
}
Console.WriteLine($"S05-MIGRATION done version={target} at={DateTimeOffset.UtcNow:O}");
return 0;
