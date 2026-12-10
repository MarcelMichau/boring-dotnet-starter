using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SurveyFit.Surveys.Imported.Domain.Shared;
using SurveyFit.Surveys.Imported.Domain.Surveys;
using SurveyFit.Surveys.Imported.Domain.Users;

namespace SurveyFit.Surveys.Persistence;

internal sealed class NonEmptyStringConverter() : ValueConverter<NonEmptyString, string>(value => value.Value, value => NonEmptyString.Create(value));

internal sealed class SurveyMapping : IEntityTypeConfiguration<Survey>
{
    public void Configure(EntityTypeBuilder<Survey> builder)
    {
        builder.ToTable("Surveys");
        builder.HasKey(survey => survey.Id);
        builder.Property(survey => survey.Id).UseHiLo("SurveyIds", SurveysDbContext.Schema);
        builder.Property(survey => survey.Topic).HasMaxLength(250);
        builder.Property(survey => survey.RespondentType).HasMaxLength(250);
        builder.Property(survey => survey.NumberOfRespondents);
        builder.Ignore(survey => survey.IsRigged);
        builder.HasOne(survey => survey.Owner).WithMany(user => user.OwnedSurveys).HasForeignKey("OwnerId").IsRequired();
        builder.OwnsMany(survey => survey.Options, option =>
        {
            option.ToTable("SurveyOptions");
            option.WithOwner().HasForeignKey("SurveyId");
            option.Property<int>("Id");
            option.HasKey("Id");
            option.Property(value => value.OptionText).HasMaxLength(250);
            option.Property(value => value.NumberOfVotes);
            option.Property(value => value.PreferredNumberOfVotes);
            option.Ignore(value => value.IsRigged);
        });
        builder.Navigation(survey => survey.Options).HasField("_options").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class UserMapping : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).UseHiLo("UserIds", SurveysDbContext.Schema);
        builder.Property(user => user.DisplayName).HasMaxLength(250);
        builder.Property(user => user.EmailAddress).HasMaxLength(250);
        builder.Property(user => user.ExternalUserId).HasMaxLength(200);
        builder.HasIndex(user => user.ExternalUserId).IsUnique();
        builder.Navigation(user => user.OwnedSurveys).HasField("_ownedSurveys").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
