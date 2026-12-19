using Aspire.Hosting;
using Aspire.Hosting.Testing;

namespace Starter.Testing;

public sealed class SqlServerFixture : IAsyncDisposable
{
    public const string DatabaseName = "app-db";

    private readonly DistributedApplication _app;

    private SqlServerFixture(DistributedApplication app, string connectionString)
    {
        _app = app;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?> { [$"ConnectionStrings:{DatabaseName}"] = ConnectionString };

    public static Task<SqlServerFixture> StartAsync<TAppHost>(CancellationToken cancellationToken) where TAppHost : class =>
        StartupDiagnostics.StartAsync("The SQL Server test container", TimeSpan.FromMinutes(6),
            BuildAsync<TAppHost>, WaitForSqlAsync, cancellationToken);

    private static async Task<DistributedApplication> BuildAsync<TAppHost>(CancellationToken cancellationToken) where TAppHost : class
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<TAppHost>(cancellationToken);
        return await builder.BuildAsync(cancellationToken);
    }

    private static async Task<SqlServerFixture> WaitForSqlAsync(DistributedApplication app, CancellationToken cancellationToken)
    {
        await app.ResourceNotifications.WaitForResourceHealthyAsync(DatabaseName, cancellationToken);
        var connectionString = await app.GetConnectionStringAsync(DatabaseName, cancellationToken)
            ?? throw new InvalidOperationException($"The {DatabaseName} database has no connection string.");
        return new SqlServerFixture(app, connectionString);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
