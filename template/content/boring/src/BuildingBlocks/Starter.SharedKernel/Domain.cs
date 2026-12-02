namespace Starter.SharedKernel;

/// <summary>
/// Something that happened inside an aggregate, dispatched in-process before the same SaveChanges commits
/// (design-messaging.md). It also names the business verb the audit trail records (design-audit.md).
/// </summary>
public interface IDomainEvent
{
    /// <summary>Audit action, e.g. <c>orders.order.cancelled</c>.</summary>
    string AuditAction { get; }

    /// <summary>Optional reason the use case captured (never personal data).</summary>
    string? AuditReason => null;
}

/// <summary>Entities whose changes the SaveChanges interceptor writes to the module's audit trail.</summary>
public interface IAuditable;

/// <summary>
/// Opts a property (e.g. <c>RowVersion</c>) or, rarely, a whole aggregate out of the audit trail.
/// An aggregate opt-out needs a justification.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property, Inherited = true)]
public sealed class NotAuditedAttribute(string justification = "") : Attribute
{
    public string Justification { get; } = justification;
}

/// <summary>
/// Base for aggregate roots: collects domain events, carries the rowversion used for ETags, and is audited by default.
/// </summary>
public abstract class AggregateRoot : IAuditable
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>SQL rowversion; the EF Core concurrency token and the source of the ETag.</summary>
    [NotAudited("Concurrency token, changes on every write.")]
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}
