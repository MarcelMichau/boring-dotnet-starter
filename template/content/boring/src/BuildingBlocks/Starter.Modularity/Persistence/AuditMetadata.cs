using System.Reflection;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Compliance.Classification;
using Starter.SharedKernel;

namespace Starter.Modularity.Persistence;

/// <summary>How a property appears in an audit entry.</summary>
internal enum AuditTreatment
{
    /// <summary>Old and new values are recorded.</summary>
    Values,

    /// <summary>Classified data (<c>[PersonalData]</c>): only the fact that it changed is recorded.</summary>
    ChangedOnly,

    /// <summary><c>[NotAudited]</c> or a shadow property: left out.</summary>
    Excluded,
}

/// <summary>
/// The audit attributes of an entity type or property, read once per model and cached on the EF Core metadata as a
/// runtime annotation, so the SaveChanges interceptor doesn't reflect over attributes on every save. Runtime annotations
/// aren't written to migration snapshots and are filled lazily, so this also works with compiled models (which skip
/// model-building conventions).
/// </summary>
internal static class AuditMetadata
{
    private const string NotAuditedAnnotation = "Starter:Audit:NotAudited";
    private const string TreatmentAnnotation = "Starter:Audit:Treatment";

    /// <summary>True unless the entity type is marked <c>[NotAudited]</c>.</summary>
    public static bool IsAudited(this IEntityType entityType) =>
        !entityType.GetOrAddRuntimeAnnotationValue(
            NotAuditedAnnotation,
            static type => type!.ClrType.GetCustomAttribute<NotAuditedAttribute>() is not null,
            entityType);

    public static AuditTreatment GetAuditTreatment(this IProperty property) =>
        property.GetOrAddRuntimeAnnotationValue(TreatmentAnnotation, static p => Treatment(p!), property);

    private static AuditTreatment Treatment(IProperty property) => property switch
    {
        _ when property.IsShadowProperty() => AuditTreatment.Excluded,
        { PropertyInfo: { } info } when info.GetCustomAttribute<NotAuditedAttribute>() is not null => AuditTreatment.Excluded,
        { PropertyInfo: { } info } when info.GetCustomAttribute<DataClassificationAttribute>() is not null => AuditTreatment.ChangedOnly,
        _ => AuditTreatment.Values,
    };
}
