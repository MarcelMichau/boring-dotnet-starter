using Aspire.Hosting;

namespace SqlTest;

public sealed class AppHost
{
    public static void Main(string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(args);
        builder.AddSqlServer("sql").AddDatabase("orders");
        builder.Build().Run();
    }
}
