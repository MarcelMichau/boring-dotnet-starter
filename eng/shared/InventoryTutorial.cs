using System.Text.RegularExpressions;

static class InventoryTutorial
{
    public static void Apply(string repository)
    {
        const string inventory = "src/Modules/Inventory/Acme.Shop.Inventory";
        const string orders = "src/Modules/Orders/Acme.Shop.Orders";
        const string tests = "tests/Modules/Orders/Acme.Shop.Orders.IntegrationTests";
        const string system = "tests/Acme.Shop.SystemTests/OrderMessagingTests.cs";

        string[] lessons = ["inventory", "stock-endpoint", "stock-event", "stock-replay"];
        var snippets = lessons.Select(name => Path.Combine(repository, "docs", "tutorials", name + ".md"))
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"(?ms)^```csharp\r?\n(.*?)\r?\n```"))
            .Select(match => match.Groups[1].Value).ToList();

        string Code(string marker)
        {
            var matches = snippets.Where(code => code.Contains(marker, StringComparison.Ordinal)).ToList();
            return matches.Count == 1 ? matches[0] : throw new CaseFailure($"Expected one tutorial snippet containing '{marker}', found {matches.Count}.");
        }

        void Create(string path, string marker)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Code(marker) + Environment.NewLine);
        }

        static void Replace(string file, string before, string after) =>
            Files.Edit(file, text => Files.Replace(text, before, after));

        Create($"{inventory}/Domain/StockItem.cs", "class StockItem(");
        var context = $"{inventory}/Persistence/InventoryDbContext.cs";
        Replace(context, "using Microsoft.EntityFrameworkCore;", "using Acme.Shop.Inventory.Domain;\nusing Microsoft.EntityFrameworkCore;");
        Replace(context, "public DbSet<AuditEntry>", Code("DbSet<StockItem>") + "\n    public DbSet<AuditEntry>");
        Replace(context, "modelBuilder.HasDefaultSchema(Schema);", "modelBuilder.HasDefaultSchema(Schema);\n" + Code("modelBuilder.Entity<StockItem>"));

        Create($"{inventory}/Features/GetStock/GetStockEndpoint.cs", "class GetStockEndpoint");
        Create("tests/Modules/Inventory/Acme.Shop.Inventory.IntegrationTests/StockTests.cs", "class StockTests");
        var module = $"{inventory}/InventoryModule.cs";
        Replace(module, "GetInventoryAuditEndpoint.Map(module);", "GetInventoryAuditEndpoint.Map(module);\n" + Code("GetStockEndpoint.Map(module)"));

        Create($"{orders}.Contracts/IntegrationEvents/StockRequestedV1.cs", "record StockRequestedV1");
        Replace($"{orders}.Contracts/IntegrationEvents/OrderPlacedV1.cs", "[JsonSerializable(typeof(OrderPlacedV1))]",
            "[JsonSerializable(typeof(OrderPlacedV1))]\n[JsonSerializable(typeof(StockRequestedV1))]");
        Files.Edit($"{orders}/OrdersModule.cs", text => Files.ReplacePattern(text, @"Publications: \[.*\],", Code("PublishedIntegrationEvent.For(")));
        Files.Edit($"{orders}/IntegrationEvents/Publishing/OrderPlacedPublisher.cs", text =>
            Files.ReplacePattern(text, @"(?s)public Task HandleAsync.*?\n    }", Code("HandleAsync(OrderPlaced ")));

        if (Shell.Run("dotnet", ["reference", "add", $"{orders}.Contracts", "--project", inventory]) != 0)
        {
            throw new CaseFailure("Could not reference Orders contracts from Inventory.");
        }

        Create($"{inventory}/IntegrationEvents/Consuming/StockRequestedConsumer.cs", "class StockRequestedConsumer");
        Files.Edit(module, text => "using Acme.Shop.Inventory.Features.GetStock;\n" + Code("using Acme.Shop.Inventory.IntegrationEvents.Consuming;") + "\n"
            + Files.ReplacePattern(text, @"public MessagingDescription Messaging .*;", Code("public MessagingDescription Messaging")));

        Files.Edit($"{tests}/PlaceOrderTests.cs", text =>
            Files.ReplacePattern(text, @"var outbox = await OrdersApi.QueryAsync.*;", Code("var outbox = await OrdersApi.QueryAsync")));
        Replace($"{tests}/OrderPlacedConsumerTests.cs", "SingleAsync(m => m.OrderingKey", "SingleAsync(m => m.Type == OrderPlacedV1.Subject && m.OrderingKey");
        Files.Edit(system, text => Files.ReplacePattern(text, @"private async Task<string> OutboxMessageIdAsync.*\r?\n.*;", Code("private async Task<string> OutboxMessageIdAsync")));
        Replace(system, "private async Task<Guid> PlaceOrderAsync()", "private async Task<Guid> PlaceOrderAsync(string sku = \"SKU-1\")");
        Replace(system, "new { sku = \"SKU-1\",", "new { sku,");
        Replace(system, "string originalMessageId, string subscription)", "string originalMessageId, string subscription, string? subject)");
        Replace(system, "Subject = OrderPlacedV1.Subject,", "Subject = subject ?? OrderPlacedV1.Subject,");
        const string replay = "private async Task<Guid> AssertReplayHandledOnceAsync";
        Files.Edit(system, text =>
        {
            var start = text.IndexOf(replay, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new CaseFailure($"Missing replay helper in {system}.");
            }

            var method = Files.Replace(text[start..], replay + "(string subscription)",
                replay + "(string subscription, string? subject = null, string sku = \"SKU-1\")");
            method = Files.Replace(method, "PlaceOrderAsync()", "PlaceOrderAsync(sku)", firstOnly: true);
            method = Files.Replace(method, "OutboxMessageIdAsync(orderId)", "OutboxMessageIdAsync(orderId, subject)", firstOnly: true);
            return text[..start] + Code("StockRequestedV1_Replayed_AllocatesOnce") + "\n\n    " + method;
        });
        Replace(system, "Replay(payload, orderId, messageId, subscription)", "Replay(payload, orderId, messageId, subscription, subject)");
    }
}
