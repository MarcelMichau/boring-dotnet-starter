using Microsoft.Extensions.Compliance.Classification;

namespace Starter.SharedKernel;

public static class DataClassifications
{
    public const string TaxonomyName = "Starter";

    public static DataClassification PersonalData { get; } = new(TaxonomyName, nameof(PersonalData));
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class PersonalDataAttribute() : DataClassificationAttribute(DataClassifications.PersonalData);
