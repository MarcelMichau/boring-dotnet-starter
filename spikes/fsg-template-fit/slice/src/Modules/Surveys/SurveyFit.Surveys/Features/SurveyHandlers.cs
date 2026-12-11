using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SurveyFit.Messaging;
using SurveyFit.Modularity;
using SurveyFit.Modularity.Persistence;
using SurveyFit.SharedKernel;
using SurveyFit.Surveys.Contracts.IntegrationEvents;
using SurveyFit.Surveys.Imported.Domain.Shared;
using SurveyFit.Surveys.Imported.Domain.Surveys;
using SurveyFit.Surveys.Imported.Domain.Users;
using SurveyFit.Surveys.Persistence;

namespace SurveyFit.Surveys.Features;

internal union RegisterResult(RegistrationResponse, ForbiddenError);
internal union CreateSurveyResult(VersionedSurvey, RuleBrokenError, ForbiddenError);
internal union GetSurveyResult(VersionedSurvey, NotFoundError, ForbiddenError);
internal union ListSurveysResult(SurveyResponse[], ForbiddenError);
internal union DeleteSurveyResult(SurveyDeleted, NotFoundError, ForbiddenError, PreconditionFailedError);

internal sealed class SurveyHandlers(SurveysDbContext db, ICurrentActor actor, TimeProvider clock)
{
    private NonEmptyString Subject => NonEmptyString.Create(actor.Actor.Id);

    public async Task<RegisterResult> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        if (actor.Actor.Type != ActorType.User) return UserRequired();
        var subject = Subject;
        var existing = await db.Users.SingleOrDefaultAsync(user => user.ExternalUserId == subject, ct);
        if (existing is not null) return new RegistrationResponse(existing.Id, false);
        var user = new User(NonEmptyString.Create(request.DisplayName), NonEmptyString.Create(request.EmailAddress), subject);
        await db.Users.AddAsync(user, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            return new RegistrationResponse(user.Id, true);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Each request has its own DbContext; discard the failed registration's audit entries too.
            db.ChangeTracker.Clear();
            existing = await db.Users.SingleOrDefaultAsync(value => value.ExternalUserId == subject, ct);
            if (existing is null) throw;
            return new RegistrationResponse(existing.Id, false);
        }
    }

    public async Task<CreateSurveyResult> CreateAsync(CreateSurveyRequest request, CancellationToken ct)
    {
        var owner = await RegisteredUserAsync(ct);
        if (owner is null) return RegistrationRequired();
        Survey survey;
        try
        {
            survey = new Survey(owner, NonEmptyString.Create(request.SurveyTopic), request.NumberOfRespondents,
                NonEmptyString.Create(request.RespondentType), clock.GetUtcNow());
            survey.AddSurveyOptions(request.SurveyOptions.Select(option => new SurveyOption(NonEmptyString.Create(option.OptionText), option.PreferredNumberOfVotes)));
            survey.CalculateOutcome();
        }
        catch (SurveyDomainException exception)
        {
            return new RuleBrokenError("survey.domain.exception", exception.Message);
        }
        await db.Surveys.AddAsync(survey, ct);
        await db.SaveChangesAsync(ct);
        return new VersionedSurvey(SurveyResponse.From(survey), survey.ETag());
    }

    public async Task<GetSurveyResult> GetAsync(int id, CancellationToken ct)
    {
        var owner = await RegisteredUserAsync(ct);
        if (owner is null) return RegistrationRequired();
        var survey = await OwnedAsync(id, owner.Id).AsNoTracking().SingleOrDefaultAsync(ct);
        return survey is null ? Missing(id) : new VersionedSurvey(SurveyResponse.From(survey), survey.ETag());
    }

    public async Task<ListSurveysResult> ListAsync(CancellationToken ct)
    {
        var owner = await RegisteredUserAsync(ct);
        if (owner is null) return RegistrationRequired();
        var surveys = await db.Surveys.AsNoTracking().Where(survey => EF.Property<int>(survey, "OwnerId") == owner.Id)
            .OrderBy(survey => survey.Id).ToListAsync(ct);
        return surveys.Select(SurveyResponse.From).ToArray();
    }

    public async Task<DeleteSurveyResult> DeleteAsync(int id, IfMatch expected, CancellationToken ct)
    {
        var owner = await RegisteredUserAsync(ct);
        if (owner is null) return RegistrationRequired();
        var survey = await OwnedAsync(id, owner.Id).SingleOrDefaultAsync(ct);
        if (survey is null) return Missing(id);
        if (!expected.Matches(survey)) return new PreconditionFailedError("survey", Id(id));
        db.UseExpectedVersion(survey, expected);
        db.Surveys.Remove(survey);
        var conflict = await db.TrySaveChangesAsync("survey", Id(id), ct);
        return conflict is null ? new SurveyDeleted() : conflict;
    }

    private IQueryable<Survey> OwnedAsync(int id, int ownerId) =>
        db.Surveys.Where(survey => survey.Id == id && EF.Property<int>(survey, "OwnerId") == ownerId);

    private Task<User?> RegisteredUserAsync(CancellationToken ct)
    {
        if (actor.Actor.Type != ActorType.User) return Task.FromResult<User?>(null);
        var subject = Subject;
        return db.Users.SingleOrDefaultAsync(user => user.ExternalUserId == subject, ct);
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
    private static NotFoundError Missing(int id) => new("survey", Id(id));
    private static ForbiddenError RegistrationRequired() => new("user.not-registered", "Register the current user before accessing Surveys.");
    private static ForbiddenError UserRequired() => new("user.required", "Registration requires a delegated user.");
}

internal sealed class SurveyCreatedPublisher(SurveysDbContext db, Outbox outbox) : IDomainEventHandler<SurveyCreatedDomainEvent>
{
    public Task HandleAsync(SurveyCreatedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        outbox.Add(db, new SurveyCreatedV1(domainEvent.Survey.Id, domainEvent.Survey.NumberOfRespondents, domainEvent.OccurredAt));
        return Task.CompletedTask;
    }
}
