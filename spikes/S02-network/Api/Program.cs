using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Azure.Data.AppConfiguration;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Data.SqlClient;
using StackExchange.Redis;

// S02 probe: reach every dependency from inside the VNet and report the address it resolved to.
var builder = WebApplication.CreateBuilder(args);
builder.AddSqlServerClient("probe-db");
builder.AddAzureKeyVaultClient(Find(builder.Configuration, "-kv"));
builder.AddAzureServiceBusClient("probe");
builder.AddRedisClientBuilder(Find(builder.Configuration, "-redis")).WithAzureAuthentication();
var app = builder.Build();

app.MapGet("/", () => new { shape = app.Configuration["ProbeShape"] });
app.MapGet("/probe", (IServiceProvider sp) => Probe(sp, app.Configuration));
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
{
    // Logged so the internal (prod) shape can be checked from outside the VNet via console logs.
    var result = await Probe(app.Services, app.Configuration);
    Console.WriteLine("S02-PROBE " + JsonSerializer.Serialize(result));
}));
app.Run();

static string Find(IConfiguration config, string suffix) =>
    config.GetSection("ConnectionStrings").GetChildren().Single(c => c.Key.EndsWith(suffix)).Key;

static async Task<Dictionary<string, object>> Probe(IServiceProvider sp, IConfiguration config)
{
    var results = new Dictionary<string, object> { ["shape"] = config["ProbeShape"] ?? "" };
    async Task Check(string name, string? host, Func<Task<string>> call)
    {
        var sw = Stopwatch.StartNew();
        string ip = "";
        try
        {
            if (host is not null) ip = string.Join(",", (await Dns.GetHostAddressesAsync(host)).Select(a => a.ToString()));
            var detail = await call();
            results[name] = new { ok = true, host, ip, isPrivate = ip.StartsWith("10."), detail, ms = sw.ElapsedMilliseconds };
        }
        catch (Exception e)
        {
            results[name] = new { ok = false, host, ip, isPrivate = ip.StartsWith("10."), error = $"{e.GetType().Name}: {e.Message.Split('\n')[0]}" };
        }
    }

    var sql = sp.GetRequiredService<SqlConnection>();
    await Check("sql", new SqlConnectionStringBuilder(sql.ConnectionString).DataSource.Replace("tcp:", "").Split(',')[0], async () =>
    {
        await sql.OpenAsync();
        await using var cmd = sql.CreateCommand();
        cmd.CommandText = "SELECT SUSER_SNAME()";
        var user = (string?)await cmd.ExecuteScalarAsync();
        await sql.CloseAsync();
        return $"connected as {user}";
    });

    var secrets = sp.GetRequiredService<SecretClient>();
    await Check("keyVault", secrets.VaultUri.Host, async () => $"secret length {(await secrets.GetSecretAsync("probe-secret")).Value.Value.Length}");

    var appConfigEndpoint = new Uri(config.GetSection("ConnectionStrings").GetChildren().Single(c => c.Key.EndsWith("-appcfg")).Value!);
    await Check("appConfig", appConfigEndpoint.Host, async () =>
    {
        var client = new ConfigurationClient(appConfigEndpoint, new DefaultAzureCredential());
        var count = 0;
        await foreach (var _ in client.GetConfigurationSettingsAsync(new SettingSelector())) count++;
        return $"{count} settings";
    });

    var redis = sp.GetRequiredService<IConnectionMultiplexer>();
    await Check("redis", redis.Configuration.Split(',')[0].Split(':')[0], async () => $"ping {(await redis.GetDatabase().PingAsync()).TotalMilliseconds:F0} ms");

    var serviceBus = sp.GetRequiredService<ServiceBusClient>();
    await Check("serviceBus", serviceBus.FullyQualifiedNamespace, async () =>
    {
        await using var sender = serviceBus.CreateSender("probe");
        await sender.SendMessageAsync(new ServiceBusMessage("probe"));
        return "sent to queue probe";
    });
    return results;
}
