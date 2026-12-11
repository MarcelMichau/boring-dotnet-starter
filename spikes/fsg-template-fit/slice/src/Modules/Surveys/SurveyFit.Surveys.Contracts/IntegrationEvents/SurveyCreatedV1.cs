using System.Text.Json;
using System.Text.Json.Serialization;
using SurveyFit.SharedKernel;

namespace SurveyFit.Surveys.Contracts.IntegrationEvents;

// No profile, survey wording, or tracked EF graph crosses the module boundary.
public sealed record SurveyCreatedV1(int SurveyId, int NumberOfRespondents, DateTimeOffset CreatedAt) : IIntegrationEvent
{
    public static string Subject => "surveys.survey-created.v1";
    public string OrderingKey => SurveyId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SurveyCreatedV1))]
public sealed partial class SurveyIntegrationEventsJsonContext : JsonSerializerContext;
