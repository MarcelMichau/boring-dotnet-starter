using SurveyFit.Surveys.Imported.Domain.Shared;
using SurveyFit.Surveys.Imported.Domain.Surveys;
using SurveyFit.Surveys.Imported.Domain.Users;

namespace SurveyFit.Surveys.Tests;

[TestClass]
public sealed class SurveyBehaviorTests
{
    private static readonly int[] s_fixedVotes = [800_000, 100_000, 0];
    private static Survey Create(int respondents = 1_000_000) => new(
        new User(NonEmptyString.Create("Developer"), NonEmptyString.Create("dev@example.test"), NonEmptyString.Create("subject-1")),
        NonEmptyString.Create("Tabs or spaces?"), respondents, NonEmptyString.Create("Developers"),
        new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero));

    [TestMethod]
    public void RandomOutcome_AssignsEveryVote_AndResetsOnRecalculation()
    {
        var survey = Create();
        survey.AddSurveyOption(NonEmptyString.Create("Tabs"));
        survey.AddSurveyOption(NonEmptyString.Create("Spaces"));
        survey.CalculateOutcome();
        Assert.AreEqual(survey.NumberOfRespondents, survey.Options.Sum(o => o.NumberOfVotes));
        survey.CalculateOutcome();
        Assert.AreEqual(survey.NumberOfRespondents, survey.Options.Sum(o => o.NumberOfVotes));
    }

    [TestMethod]
    public void FixedOutcome_PreservesUnassignedVotes_AndResetsOnRecalculation()
    {
        var survey = Create();
        survey.AddSurveyOption(NonEmptyString.Create("Tabs"), 800_000);
        survey.AddSurveyOption(NonEmptyString.Create("Spaces"), 100_000);
        survey.AddSurveyOption(NonEmptyString.Create("Neither"));
        survey.CalculateOutcome();
        survey.CalculateOutcome();
        CollectionAssert.AreEqual(s_fixedVotes, survey.Options.Select(o => o.NumberOfVotes).ToArray());
        Assert.IsTrue(survey.IsRigged);
    }

    [TestMethod]
    public void OneSidedOutcome_ReplacesPriorOutcome_WithOneWinner()
    {
        var survey = Create();
        survey.AddSurveyOption(NonEmptyString.Create("Tabs"), 800_000);
        survey.AddSurveyOption(NonEmptyString.Create("Spaces"), 100_000);
        survey.CalculateOutcome();
        survey.CalculateOneSidedOutcome();
        survey.CalculateOneSidedOutcome();
        Assert.AreEqual(1, survey.Options.Count(o => o.NumberOfVotes > 0));
        Assert.AreEqual(survey.NumberOfRespondents, survey.Options.Sum(o => o.NumberOfVotes));
    }

    [TestMethod]
    public void DuplicateOptions_AreRejectedIgnoringCaseAndWhitespace()
    {
        var survey = Create();
        survey.AddSurveyOption(NonEmptyString.Create("Tabs"));
        Assert.ThrowsExactly<SurveyDomainException>(() => survey.AddSurveyOption(NonEmptyString.Create(" TABS ")));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(101)]
    public void InvalidPreferredVotes_AreRejected(int preferred)
    {
        var survey = Create(100);
        Assert.ThrowsExactly<SurveyDomainException>(() => survey.AddSurveyOption(NonEmptyString.Create("Tabs"), preferred));
    }

    [TestMethod]
    public void CombinedPreferredVotes_CannotExceedRespondents()
    {
        var survey = Create(100);
        survey.AddSurveyOption(NonEmptyString.Create("Tabs"), 80);
        Assert.ThrowsExactly<SurveyDomainException>(() => survey.AddSurveyOption(NonEmptyString.Create("Spaces"), 21));
    }

    [TestMethod]
    public void EmptyOptions_CannotGenerateAnOutcome() =>
        Assert.ThrowsExactly<SurveyDomainException>(() => Create().CalculateOutcome());

    [TestMethod]
    public void Creation_RaisesOneSurveyCreatedEvent_AndRetainsOwner()
    {
        var survey = Create();
        var created = Assert.IsInstanceOfType<SurveyCreatedDomainEvent>(survey.DomainEvents.Single());
        Assert.AreSame(survey, created.Survey);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero), created.OccurredAt);
        Assert.AreEqual("subject-1", survey.Owner.ExternalUserId.Value);
    }

    [TestMethod]
    public void NonEmptyStringAdapter_PreservesValueEqualityAndValidation()
    {
        Assert.AreEqual(NonEmptyString.Create("Tabs"), NonEmptyString.Create("Tabs"));
        Assert.AreNotEqual(NonEmptyString.Create("Tabs"), NonEmptyString.Create("tabs"));
        Assert.ThrowsExactly<InvalidOperationException>(() => NonEmptyString.Create(" "));
    }
}
