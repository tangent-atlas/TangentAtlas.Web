// <copyright file="PersonDetailsStepsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.People;

/// <summary>What each step of the identity check still needs.</summary>
public sealed class PersonDetailsStepsTests
{
    [Fact]
    public void NothingIsDoneToBeginWith() =>
        Assert.DoesNotContain(PersonDetailsSteps.All, step => step.IsDone(new PersonDetailsAnswer()));

    [Fact]
    public void AStepIsDoneWithoutItsOptionalAnswers()
    {
        var details = new PersonDetailsAnswer { FirstName = "Patricia", LastName = "Example" };
        Assert.Equal(["Date of birth"], Step("name").Missing(details));
        Assert.True(Step("name").IsDone(details with { DateOfBirth = new DateOnly(1980, 2, 29) }));
    }

    [Theory]
    [InlineData("USA", "City, State, ZIP code")]
    [InlineData("FRA", "City")]
    public void AnAddressNeedsWhatItsCountryHas(string country, string missing) =>
        Assert.Equal(missing, string.Join(", ", Step("contact").Missing(new PersonDetailsAnswer { Phone = "212 555 0100", HomeAddress = new() { Street = "1 Main St", Country = country } })));

    // The identification rule asks Americans for a taxpayer number, and foreigners for that or a government's ID.
    [Theory]
    [InlineData("Citizen", null, true, false)]
    [InlineData("PermanentResident", null, true, false)]
    [InlineData("Visa", null, false, true)]
    [InlineData("None", null, false, true)]
    [InlineData("None", "9999", false, false)]
    public void WhichNumberIsNeededDependsOnWhoTheyAre(string status, string? taxIdEnding, bool needsTaxId, bool needsDocument)
    {
        var details = new PersonDetailsAnswer { UnitedStatesStatus = status, TaxIdEnding = taxIdEnding };
        Assert.Equal(needsTaxId, Step("citizenship").Missing(details).Contains("Taxpayer number"));
        Assert.Equal(needsDocument, !Step("government-id").IsOptional(details));
    }

    [Fact]
    public void AYesAsksWhich()
    {
        var details = new PersonDetailsAnswer { IsForThemselves = true, IsBrokerAffiliated = false, IsControlPerson = true, IsPoliticallyExposed = false, IsFamilyPoliticallyExposed = false };
        Assert.Equal(["Which company"], Step("disclosures").Missing(details));
        Assert.True(Step("disclosures").IsDone(details with { ControlledCompany = "Acme" }));
    }

    [Fact]
    public void ATrustedContactIsOptional() => Assert.True(Step("trusted-contact").IsOptional(new PersonDetailsAnswer()));

    private static PersonDetailsStep Step(string slug) => PersonDetailsSteps.All.Single(step => step.Slug == slug);
}
