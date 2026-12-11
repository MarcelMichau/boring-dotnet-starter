using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using SurveyFit.Surveys.Imported.Domain.Surveys;

namespace SurveyFit.Surveys.Features;

// Profile fields are an explicit test input; production registration needs a trusted profile source.
internal sealed record RegisterRequest(
    [Required, StringLength(250)] string DisplayName,
    [Required, StringLength(250), EmailAddress] string EmailAddress);
internal sealed record RegistrationResponse(int Id, bool IsNewRegistration);
internal sealed record CreateSurveyRequest(
    [Required, StringLength(250)] string SurveyTopic,
    [Range(1, 1_000_000)] int NumberOfRespondents,
    [Required, StringLength(250)] string RespondentType,
    [Required, MinLength(1), MaxLength(100)] SurveyOptionRequest[] SurveyOptions);
internal sealed record SurveyOptionRequest([Required, StringLength(250)] string OptionText, int PreferredNumberOfVotes);
internal sealed record SurveyOptionResponse(string OptionText, int PreferredNumberOfVotes, int NumberOfVotes);
internal sealed record SurveyResponse(int Id, string SurveyTopic, int NumberOfRespondents, string RespondentType, SurveyOptionResponse[] SurveyOptions)
{
    public static SurveyResponse From(Survey survey) => new(survey.Id, survey.Topic.Value, survey.NumberOfRespondents, survey.RespondentType.Value,
        survey.Options.Select(option => new SurveyOptionResponse(option.OptionText.Value, option.PreferredNumberOfVotes, option.NumberOfVotes)).ToArray());
}
internal sealed record VersionedSurvey(SurveyResponse Survey, string ETag);
internal sealed record SurveyDeleted;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(RegistrationResponse))]
[JsonSerializable(typeof(CreateSurveyRequest))]
[JsonSerializable(typeof(SurveyResponse))]
[JsonSerializable(typeof(SurveyResponse[]))]
internal sealed partial class SurveyJsonContext : JsonSerializerContext;
