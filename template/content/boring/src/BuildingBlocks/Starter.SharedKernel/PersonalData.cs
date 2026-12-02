using Microsoft.Extensions.Compliance.Classification;

namespace Starter.SharedKernel;

/// <summary>
/// The data classifications the solution uses. Classified values are redacted in logs and never copied
/// into the audit trail (design-audit.md, design-observability.md).
/// </summary>
public static class DataClassifications
{
    public const string TaxonomyName = "Starter";

    public static DataClassification PersonalData { get; } = new(TaxonomyName, nameof(PersonalData));
}

/// <summary>Marks a property that holds personal data.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class PersonalDataAttribute() : DataClassificationAttribute(DataClassifications.PersonalData);
