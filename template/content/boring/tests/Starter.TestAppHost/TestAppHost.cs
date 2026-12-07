namespace Starter.TestAppHost;

public sealed class TestAppHost
{
    public static void Main(string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(args);
        builder.AddSqlServer("sql").AddDatabase("app-db");
        builder.Build().Run();
    }
}
