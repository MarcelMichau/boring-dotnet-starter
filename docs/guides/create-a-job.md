---
description: Register a scheduled Worker job that counts orders and run it locally.
---
# Create a background job

Count Orders each morning at 06:00 UTC. The database is the only infrastructure dependency. Test manually in Aspire before relying on the schedule.

## 1. Implement the job

Create `src/Modules/Orders/Acme.Shop.Orders/Jobs/CountOrdersJob.cs`.

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Acme.Shop.Modularity.Jobs;
using Acme.Shop.Orders.Persistence;

namespace Acme.Shop.Orders.Jobs;

internal sealed partial class CountOrdersJob(
    OrdersDbContext db, ILogger<CountOrdersJob> logger) : IJob
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var count = await db.Orders.CountAsync(cancellationToken);
        LogCount(logger, count);
        return 0;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order count: {Count}")]
    private static partial void LogCount(ILogger logger, int count);
}
```

Pass cancellation through to EF Core. A zero exit code signals success.

## 2. Declare the schedule and access

In `OrdersModule.cs`, add this entry to the existing `Jobs` collection. Keep the expiry job.

```csharp
JobDescription.For<CountOrdersJob>(
    "orders-count", "0 6 * * *", JobAccess.Database, AddCore),
```

`AddCore` registers the module database context for this job process. Use a unique name and grant only the access the job needs. Use `null` for the schedule if it should only run on demand.

## 3. Check the count

Restart Aspire, [place an order](../getting-started/first-order.md) and [start the job](run-a-job.md) named `orders-count`. Look for `Order count:` in the logs and exit code 0. An existing database may have more than one order.

If the resource is missing, restart the AppHost itself. It reads job declarations when building the resource model.
