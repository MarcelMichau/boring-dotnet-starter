using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Starter.Modularity.Idempotency;

namespace Starter.Platform.Idempotency;

/// <summary>
/// Cross-cutting infrastructure tables in the <c>platform</c> schema (design-solution-layout.md): idempotency records.
/// Infrastructure, not business data, so no audit trail.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public const string Schema = "platform";

    internal DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<IdempotencyRecord>(record =>
        {
            record.ToTable("IdempotencyRecords");
            record.HasKey(r => new { r.CallerId, r.Key });
            record.Property(r => r.CallerId).HasMaxLength(200);
            record.Property(r => r.Key).HasMaxLength(IdempotencyEndpoints.MaxKeyLength);
            record.Property(r => r.RequestHash).HasMaxLength(64).IsFixedLength();
            record.Property(r => r.State).HasConversion<string>().HasMaxLength(20);
            record.Property(r => r.Version).IsRowVersion();
            record.HasIndex(r => r.ExpiresAt);
        });
    }
}

internal enum IdempotencyState
{
    InProgress,
    Completed,
}

/// <summary>One create request per caller and key, kept 24 hours (design-api-pipeline.md).</summary>
internal sealed class IdempotencyRecord
{
    public required string CallerId { get; init; }

    public required string Key { get; init; }

    public required string RequestHash { get; set; }

    public IdempotencyState State { get; set; }

    /// <summary>An in-progress request owns the key until then (60 s); after that, a retry may take it over.</summary>
    public DateTimeOffset LeaseUntil { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public int? ResponseStatus { get; set; }

    /// <summary>JSON object of the replayed headers: Location, ETag, Content-Type.</summary>
    public string? ResponseHeaders { get; set; }

    public byte[]? ResponseBody { get; set; }

    /// <summary>Concurrency token: of two retries taking over a lapsed lease, only one wins.</summary>
    public byte[] Version { get; set; } = [];
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without a running app.</summary>
internal sealed class PlatformDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseSqlServer("Server=design-time-only", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PlatformDbContext.Schema))
            .Options);
}
