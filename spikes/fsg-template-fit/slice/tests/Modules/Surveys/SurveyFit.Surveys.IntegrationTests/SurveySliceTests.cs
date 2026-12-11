using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SurveyFit.Surveys.Contracts;
using SurveyFit.Surveys.Features;
using SurveyFit.Testing;

namespace SurveyFit.Surveys.IntegrationTests;

[TestClass]
public sealed class SurveySliceTests
{
    private static readonly int[] s_expectedVotes = [800_000, 100_000, 0];
    public TestContext TestContext { get; set; } = null!;
    private CancellationToken Ct => TestContext.CancellationToken;

    [TestMethod]
    public async Task RegisteredOwner_CreatesReadsListsAndDeletes_WithAuditAndOutbox()
    {
        var subject = ApiFactory.NewObjectId();
        using var client = SurveysApi.Api.CreateUserClientAs(subject, SurveysPermissions.Read, SurveysPermissions.Write);
        var user = await RegisterAsync(client);
        var (survey, etag) = await CreateAsync(client);
        Assert.AreNotEqual(0, survey.Id);
        Assert.AreNotEqual(0, user.Id);
        CollectionAssert.AreEqual(s_expectedVotes, survey.SurveyOptions.Select(option => option.NumberOfVotes).ToArray());

        using var read = await client.GetAsync(new Uri($"/v1/surveys/{survey.Id}", UriKind.Relative), Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, read);
        Assert.AreEqual(etag, read.Headers.ETag?.ToString());
        var reloaded = await read.Content.ReadFromJsonAsync<SurveyResponse>(Ct);
        Assert.AreEqual(survey, reloaded is null ? null : reloaded with { SurveyOptions = survey.SurveyOptions });
        CollectionAssert.AreEqual(survey.SurveyOptions, reloaded!.SurveyOptions);
        var mine = await client.GetFromJsonAsync<SurveyResponse[]>("/v1/surveys/user", Ct);
        Assert.AreEqual(survey.Id, mine!.Single().Id);

        var evidence = await SurveysApi.QueryAsync(async db => (
            Audit: await db.AuditEntries.SingleAsync(value => value.EntityType == "Survey" && value.EntityId == survey.Id.ToString(CultureInfo.InvariantCulture) && value.Action == "surveys.survey.created", Ct),
            Outbox: await db.OutboxMessages.SingleAsync(value => value.OrderingKey == survey.Id.ToString(CultureInfo.InvariantCulture), Ct)));
        Assert.AreEqual(subject, evidence.Audit.ActorId);
        Assert.AreEqual(subject, evidence.Outbox.InitiatedBy);
        Assert.AreEqual("surveys.survey-created.v1", evidence.Outbox.Type);
        Assert.AreEqual(survey.Id, JsonElement.Parse(evidence.Outbox.Payload).GetProperty("surveyId").GetInt32());
        Assert.DoesNotContain("Tabs", evidence.Audit.Changes);
        Assert.DoesNotContain("Spaces", evidence.Audit.Changes);
        Assert.DoesNotContain("example.test", evidence.Audit.Changes);

        using var deleted = await DeleteAsync(client, survey.Id, etag);
        await HttpAssert.StatusAsync(HttpStatusCode.NoContent, deleted);
        using var gone = await client.GetAsync(new Uri($"/v1/surveys/{survey.Id}", UriKind.Relative), Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, gone);
        Assert.IsEmpty((await client.GetFromJsonAsync<SurveyResponse[]>("/v1/surveys/user", Ct))!);
        Assert.AreEqual(0, await SurveysApi.QueryAsync(db => db.Surveys.CountAsync(value => value.Id == survey.Id, Ct)));
        Assert.AreEqual(1, await SurveysApi.QueryAsync(db => db.AuditEntries.CountAsync(value => value.EntityType == "Survey" && value.EntityId == survey.Id.ToString(CultureInfo.InvariantCulture) && value.Action == "surveys.survey.deleted", Ct)));
    }

    [TestMethod]
    public async Task AnotherRegisteredUser_CannotReadListOrDeleteOwnersSurvey()
    {
        using var alice = SurveysApi.Api.CreateUserClient(SurveysPermissions.Read, SurveysPermissions.Write);
        using var bob = SurveysApi.Api.CreateUserClient(SurveysPermissions.Read, SurveysPermissions.Write);
        await RegisterAsync(alice);
        await RegisterAsync(bob);
        var (survey, etag) = await CreateAsync(alice);
        using var read = await bob.GetAsync(new Uri($"/v1/surveys/{survey.Id}", UriKind.Relative), Ct);
        using var deleted = await DeleteAsync(bob, survey.Id, etag);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, read);
        await HttpAssert.StatusAsync(HttpStatusCode.NotFound, deleted);
        Assert.IsEmpty((await bob.GetFromJsonAsync<SurveyResponse[]>("/v1/surveys/user", Ct))!);
        using var stillPresent = await alice.GetAsync(new Uri($"/v1/surveys/{survey.Id}", UriKind.Relative), Ct);
        await HttpAssert.StatusAsync(HttpStatusCode.OK, stillPresent);
    }

    [TestMethod]
    public async Task RegisteredIdentity_IsUnique_WhenRegistrationRequestsRace()
    {
        var subject = ApiFactory.NewObjectId();
        using var first = SurveysApi.Api.CreateUserClientAs(subject, SurveysPermissions.Write);
        using var second = SurveysApi.Api.CreateUserClientAs(subject, SurveysPermissions.Write);
        var registrations = await Task.WhenAll(RegisterAsync(first), RegisterAsync(second));
        Assert.AreEqual(registrations[0].Id, registrations[1].Id);
        Assert.AreEqual(1, registrations.Count(value => value.IsNewRegistration));
        using var repeatClient = SurveysApi.Api.CreateUserClientAs(subject, SurveysPermissions.Write);
        var repeated = await RegisterAsync(repeatClient);
        Assert.IsFalse(repeated.IsNewRegistration);
        Assert.AreEqual(registrations[0].Id, repeated.Id);
    }

    [TestMethod]
    public async Task UnregisteredUser_CannotCreateReadListOrDelete()
    {
        using var client = SurveysApi.Api.CreateUserClient(SurveysPermissions.Read, SurveysPermissions.Write);
        using var create = await PostAsync(client, "/v1/surveys", Request());
        using var read = await client.GetAsync(new Uri("/v1/surveys/1", UriKind.Relative), Ct);
        using var list = await client.GetAsync(new Uri("/v1/surveys/user", UriKind.Relative), Ct);
        using var delete = await DeleteAsync(client, 1, "\"AAAAAAAAAAA=\"");
        foreach (var response in new[] { create, read, list, delete })
            await HttpAssert.ProblemAsync(HttpStatusCode.Forbidden, "user.not-registered", response);
    }

    [TestMethod]
    public async Task ScopedUserAndAppRole_StillRequireDomainAuthorization()
    {
        using var anonymous = SurveysApi.Api.CreateClient();
        using var unrelated = SurveysApi.Api.CreateUserClient("Unrelated.Permission");
        using var app = SurveysApi.Api.CreateServiceClient(SurveysPermissions.Write + ".All");
        using var noToken = await anonymous.GetAsync(new Uri("/v1/surveys/user", UriKind.Relative), Ct);
        using var noScope = await unrelated.GetAsync(new Uri("/v1/surveys/user", UriKind.Relative), Ct);
        using var appRegistration = await PostAsync(app, "/v1/surveys/registration", new RegisterRequest("App", "app@example.test"));
        await HttpAssert.StatusAsync(HttpStatusCode.Unauthorized, noToken);
        await HttpAssert.StatusAsync(HttpStatusCode.Forbidden, noScope);
        await HttpAssert.ProblemAsync(HttpStatusCode.Forbidden, "user.required", appRegistration);
    }

    [TestMethod]
    public async Task ReplayedCreate_ReturnsSameSurveyAndWritesOneOutboxEvent()
    {
        using var client = SurveysApi.Api.CreateUserClient(SurveysPermissions.Read, SurveysPermissions.Write);
        await RegisterAsync(client);
        var key = Guid.NewGuid().ToString();
        using var first = await PostAsync(client, "/v1/surveys", Request(), key);
        using var replay = await PostAsync(client, "/v1/surveys", Request(), key);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, first);
        await HttpAssert.StatusAsync(HttpStatusCode.Created, replay);
        Assert.AreEqual(await first.Content.ReadAsStringAsync(Ct), await replay.Content.ReadAsStringAsync(Ct));
        Assert.AreEqual(first.Headers.ETag, replay.Headers.ETag);
        Assert.AreEqual("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        var survey = (await first.Content.ReadFromJsonAsync<SurveyResponse>(Ct))!;
        Assert.AreEqual(1, await SurveysApi.QueryAsync(db => db.OutboxMessages.CountAsync(value => value.OrderingKey == survey.Id.ToString(CultureInfo.InvariantCulture), Ct)));
    }

    [TestMethod]
    public async Task Delete_RequiresCurrentETag_AndRejectedAttemptsLeaveDataAndAuditUntouched()
    {
        using var client = SurveysApi.Api.CreateUserClient(SurveysPermissions.Read, SurveysPermissions.Write);
        await RegisterAsync(client);
        var (survey, etag) = await CreateAsync(client);
        using var missing = await DeleteAsync(client, survey.Id, null);
        await HttpAssert.StatusAsync(HttpStatusCode.PreconditionRequired, missing);
        using var malformed = await DeleteAsync(client, survey.Id, "\"invalid\"");
        await HttpAssert.StatusAsync(HttpStatusCode.PreconditionFailed, malformed);
        // A real SQL write changes rowversion even when the value is the same.
        await SurveysApi.QueryAsync(db => db.Database.ExecuteSqlAsync($"UPDATE [surveys].[Surveys] SET [NumberOfRespondents] = [NumberOfRespondents] WHERE [Id] = {survey.Id}", Ct));
        using var stale = await DeleteAsync(client, survey.Id, etag);
        await HttpAssert.StatusAsync(HttpStatusCode.PreconditionFailed, stale);
        Assert.AreEqual(1, await SurveysApi.QueryAsync(db => db.Surveys.CountAsync(value => value.Id == survey.Id, Ct)));
        Assert.AreEqual(1, await SurveysApi.QueryAsync(db => db.AuditEntries.CountAsync(value => value.EntityType == "Survey" && value.EntityId == survey.Id.ToString(CultureInfo.InvariantCulture), Ct)));
        using var latest = await client.GetAsync(new Uri($"/v1/surveys/{survey.Id}", UriKind.Relative), Ct);
        using var accepted = await DeleteAsync(client, survey.Id, latest.Headers.ETag!.ToString());
        await HttpAssert.StatusAsync(HttpStatusCode.NoContent, accepted);
    }

    [TestMethod]
    public async Task ValidationAndDomainFailures_DoNotPersistSurveyAuditOrOutbox()
    {
        var subject = ApiFactory.NewObjectId();
        using var client = SurveysApi.Api.CreateUserClientAs(subject, SurveysPermissions.Read, SurveysPermissions.Write);
        await RegisterAsync(client);
        using var tooLarge = await PostAsync(client, "/v1/surveys", Request() with { NumberOfRespondents = 1_000_001 });
        await HttpAssert.StatusAsync(HttpStatusCode.BadRequest, tooLarge);
        using var duplicate = await PostAsync(client, "/v1/surveys", Request() with { SurveyOptions = [new("Tabs", 0), new(" TABS ", 0)] });
        await HttpAssert.ProblemAsync(HttpStatusCode.UnprocessableEntity, "survey.domain.exception", duplicate);
        Assert.IsEmpty((await client.GetFromJsonAsync<SurveyResponse[]>("/v1/surveys/user", Ct))!);
        Assert.AreEqual(0, await SurveysApi.QueryAsync(db => db.AuditEntries.CountAsync(value => value.EntityType == "Survey" && value.ActorId == subject, Ct)));
        Assert.AreEqual(0, await SurveysApi.QueryAsync(db => db.OutboxMessages.CountAsync(value => value.InitiatedBy == subject, Ct)));
    }

    private static CreateSurveyRequest Request() => new("Tabs or spaces?", 1_000_000, "Developers",
        [new("Tabs", 800_000), new("Spaces", 100_000), new("Neither", 0)]);

    private async Task<RegistrationResponse> RegisterAsync(HttpClient client)
    {
        using var response = await PostAsync(client, "/v1/surveys/registration", new RegisterRequest("Developer", "dev@example.test"));
        Assert.IsTrue(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<RegistrationResponse>(Ct))!;
    }

    private async Task<(SurveyResponse Survey, string ETag)> CreateAsync(HttpClient client)
    {
        using var response = await PostAsync(client, "/v1/surveys", Request());
        await HttpAssert.StatusAsync(HttpStatusCode.Created, response);
        return ((await response.Content.ReadFromJsonAsync<SurveyResponse>(Ct))!, response.Headers.ETag!.ToString());
    }

    private async Task<HttpResponseMessage> PostAsync<T>(HttpClient client, string uri, T body, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request, Ct);
    }

    private async Task<HttpResponseMessage> DeleteAsync(HttpClient client, int id, string? etag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/v1/surveys/{id}");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);
        return await client.SendAsync(request, Ct);
    }
}
