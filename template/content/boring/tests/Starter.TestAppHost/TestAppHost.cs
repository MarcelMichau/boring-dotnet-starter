namespace Starter.TestAppHost;

/// <summary>The entry point <c>DistributedApplicationTestingBuilder.CreateAsync&lt;TestAppHost&gt;()</c> starts.</summary>
public sealed class TestAppHost
{
    public static void Main(string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(args);
        builder.AddSqlServer("sql").AddDatabase("app-db");
        builder.Build().Run();
    }
}
