using Starter.AppHost.Infrastructure;

namespace Starter.TestAppHost;

public sealed class TestAppHost
{
    public static void Main(string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(args);
        builder.AddSqlServer("sql").WithAzureSqlDatabaseImage().AddDatabase("app-db");
        builder.Build().Run();
    }
}
