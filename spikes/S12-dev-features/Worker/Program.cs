using System.Diagnostics;
using System.Diagnostics.Metrics;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.DurableTask.Worker;
using Microsoft.DurableTask.Worker.AzureManaged;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

// S10/S12/S13/S15 spike worker.
//   (no args)  long-running: two slow Service Bus subscription processors (KEDA backlog), a DTS worker that runs an
//              orchestration with a deterministic ID every minute, a gauge and a counter, logs with enduser.id.
//   send <n>   sends n messages to the topic and exits (manual job).
//   fail       exits 1 (scheduled job, for the job-failure signal).
if (args is ["fail", ..])
{
    Console.Error.WriteLine("Failing on purpose.");
    return 1;
}

var builder = WebApplication.CreateSlimBuilder(args);
TokenCredential credential = builder.Configuration["AZURE_CLIENT_ID"] is { Length: > 0 } clientId
    ? new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId))
    : new DefaultAzureCredential();

builder.Logging.AddOpenTelemetry(o => { o.IncludeScopes = true; o.IncludeFormattedMessage = true; });
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter("Starter.Messaging"))
    .WithTracing(t => t.AddSource("Starter.Messaging").AddSource("Microsoft.DurableTask*"));
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    var useCredential = builder.Configuration["Spike:NoCredential"] != "true";
    builder.Services.AddOpenTelemetry().UseAzureMonitor(o =>
    {
        if (useCredential) o.Credential = credential;
        o.SamplingRatio = 1.0f;
        o.TracesPerSecond = null;
        o.EnableTraceBasedLogsSampler = false;   // Azure/azure-sdk-for-net#65038
    });
}
else if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry().UseOtlpExporter();
}

// Azure: Aspire sets the namespace endpoint (https://<ns>.servicebus.windows.net:443/); locally a full connection string.
var serviceBusConnection = builder.Configuration.GetConnectionString("messaging")!;
builder.Services.AddSingleton(_ => serviceBusConnection.StartsWith("https://", StringComparison.Ordinal)
    ? new ServiceBusClient(new Uri(serviceBusConnection).Host, credential)
    : new ServiceBusClient(serviceBusConnection));

var dts = builder.Configuration.GetConnectionString("hub") ?? builder.Configuration["Dts:ConnectionString"];
if (dts is { Length: > 0 })
{
    builder.Services.AddDurableTaskWorker(w => w
        .AddTasks(r => r.AddOrchestrator<HelloOrchestration>().AddActivity<SayHello>())
        .UseDurableTaskScheduler(dts));
    builder.Services.AddDurableTaskClient(c => c.UseDurableTaskScheduler(dts));
}

if (args is ["send", var countText, ..])
{
    using var app = builder.Build();
    await app.StartAsync();
    var client = app.Services.GetRequiredService<ServiceBusClient>();
    await using var sender = client.CreateSender("events");
    var count = int.Parse(countText, System.Globalization.CultureInfo.InvariantCulture);
    for (var i = 0; i < count; i += 50)
    {
        using var batch = await sender.CreateMessageBatchAsync();
        for (var j = i; j < Math.Min(count, i + 50); j++)
        {
            batch.TryAddMessage(new ServiceBusMessage($"message {j}") { Subject = "spike.event" });
        }
        await sender.SendMessagesAsync(batch);
    }
    app.Logger.LogInformation("Sent {Count} messages.", count);
    await app.StopAsync();
    return 0;
}

if (args is ["logtest", var tag, ..])
{
    using var app = builder.Build();
    await app.StartAsync();
    var source = new ActivitySource("Starter.Messaging");
    var log = app.Logger;
    log.LogInformation("logtest {Tag} 1 plain", tag);
    using (log.BeginScope(new Dictionary<string, object> { ["enduser.id"] = "scope-only" }))
        log.LogInformation("logtest {Tag} 2 scope", tag);
    using (var a = source.StartActivity("logtest-span", ActivityKind.Consumer))
    {
        log.LogInformation("logtest {Tag} 3 in span (recorded={Recorded})", tag, a?.Recorded);
        using (log.BeginScope(new Dictionary<string, object> { ["enduser.id"] = "span-and-scope" }))
            log.LogInformation("logtest {Tag} 4 span and scope", tag);
        a?.SetTag("enduser.id", "x");
        log.LogInformation("logtest {Tag} 5 span with enduser tag", tag);
    }
    using (log.BeginScope(new Dictionary<string, object> { ["EndUserId"] = "plain-key" }))
        log.LogInformation("logtest {Tag} 6 scope plain key", tag);
    await Task.Delay(TimeSpan.FromSeconds(5));
    await app.StopAsync();
    return 0;
}

builder.Services.AddHostedService<SlowConsumers>();
if (dts is { Length: > 0 }) builder.Services.AddHostedService<OrchestrationStarter>();
var web = builder.Build();
web.MapGet("/", () => "ok");
await web.RunAsync();
return 0;

internal sealed class SlowConsumers(ServiceBusClient client, ILogger<SlowConsumers> logger) : BackgroundService
{
    private static readonly ActivitySource Source = new("Starter.Messaging");
    private static readonly Meter Meter = new("Starter.Messaging");
    private static readonly Counter<long> Handled = Meter.CreateCounter<long>("starter.messaging.handled");
    private static int pending = 3;
    private static readonly ObservableGauge<int> Pending = Meter.CreateObservableGauge(
        "starter.outbox.pending", () => new Measurement<int>(pending, new KeyValuePair<string, object?>("module", "orders")));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        GC.KeepAlive(Pending);
        var processors = new List<ServiceBusProcessor>();
        foreach (var subscription in new[] { "a", "b" })
        {
            var processor = client.CreateProcessor("events", subscription, new ServiceBusProcessorOptions { MaxConcurrentCalls = 1 });
            processor.ProcessMessageAsync += async e =>
            {
                using var activity = Source.StartActivity("consume", ActivityKind.Consumer);
                activity?.SetTag("enduser.id", "00000000-0000-0000-0000-00000000beef");
                using (logger.BeginScope(new Dictionary<string, object> { ["enduser.id"] = "00000000-0000-0000-0000-00000000beef" }))
                {
                    logger.LogInformation("Handling {Subject} on {Subscription} in replica {Replica}.", e.Message.Subject, subscription, Environment.MachineName);
                }
                await Task.Delay(TimeSpan.FromSeconds(3), e.CancellationToken);
                await e.CompleteMessageAsync(e.Message, e.CancellationToken);
                Handled.Add(1, new KeyValuePair<string, object?>("module", subscription), new KeyValuePair<string, object?>("outcome", "handled"));
            };
            processor.ProcessErrorAsync += e => { logger.LogWarning(e.Exception, "Processor error on {Subscription}.", subscription); return Task.CompletedTask; };
            await processor.StartProcessingAsync(stoppingToken);
            processors.Add(processor);
        }

        try { await Task.Delay(Timeout.Infinite, stoppingToken); }
        catch (OperationCanceledException) { }
        foreach (var p in processors) { await p.StopProcessingAsync(); await p.DisposeAsync(); }
    }
}

internal sealed class OrchestrationStarter(DurableTaskClient client, ILogger<OrchestrationStarter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Deterministic ID: every replica tries the same ID each minute, so only one instance starts.
            var id = $"hello-{DateTime.UtcNow:yyyyMMddHHmm}";
            try
            {
                await client.ScheduleNewOrchestrationInstanceAsync(nameof(HelloOrchestration), "spike", new StartOrchestrationOptions(id), stoppingToken);
                var state = await client.WaitForInstanceCompletionAsync(id, getInputsAndOutputs: true, stoppingToken);
                logger.LogInformation("Orchestration {Id} finished {Status}: {Output}.", id, state.RuntimeStatus, state.SerializedOutput);
                // Redelivery: the same ID again, once the first has completed.
                try
                {
                    // Deterministic IDs only prevent duplicates with dedupe statuses; without them a completed instance is restarted.
                    var dedupe = new StartOrchestrationOptions(id).WithDedupeStatuses(
                        OrchestrationRuntimeStatus.Pending, OrchestrationRuntimeStatus.Running,
                        OrchestrationRuntimeStatus.Completed, OrchestrationRuntimeStatus.Failed);
                    await client.ScheduleNewOrchestrationInstanceAsync(nameof(HelloOrchestration), "again", dedupe, stoppingToken);
                    var again = await client.WaitForInstanceCompletionAsync(id, getInputsAndOutputs: true, stoppingToken);
                    logger.LogWarning("Duplicate start of completed {Id} was accepted: {Status} {Output}.", id, again.RuntimeStatus, again.SerializedOutput);
                }
                catch (Exception duplicate) when (duplicate is not OperationCanceledException)
                {
                    logger.LogInformation("Duplicate start of completed {Id} refused: {Type} {Message}", id, duplicate.GetType().Name, duplicate.Message);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Scheduling {Id} failed: {Message}", id, ex.Message);
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}

internal sealed class HelloOrchestration : TaskOrchestrator<string, string>
{
    public override async Task<string> RunAsync(TaskOrchestrationContext context, string input) =>
        await context.CallActivityAsync<string>(nameof(SayHello), input);
}

internal sealed class SayHello : TaskActivity<string, string>
{
    public override Task<string> RunAsync(TaskActivityContext context, string input) => Task.FromResult($"hello {input}");
}
