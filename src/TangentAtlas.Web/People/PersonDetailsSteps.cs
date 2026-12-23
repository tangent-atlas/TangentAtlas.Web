// <copyright file="PersonDetailsSteps.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.People;

using System.Globalization;

/// <summary>
/// The steps of a broker's identity check, in the order brokers ask: who, where, which numbers, then work, money and
/// disclosures.  What is needed follows the customer identification rule (31 CFR 1023.220), FINRA Rule 4512 and the
/// questions of brokers' applications; a broker's own list will replace it.
/// </summary>
public static class PersonDetailsSteps
{
    /// <summary>The steps, in order.</summary>
    public static readonly IReadOnlyList<PersonDetailsStep> All =
    [
        new("name", "Legal name", Name),
        new("contact", "Contact", Contact),
        new("citizenship", "Citizenship and tax", Citizenship),
        new("government-id", "Government ID", GovernmentId),
        new("employment", "Employment", Employment),
        new("finances", "Finances", Finances),
        new("investing", "Investing", Investing),
        new("disclosures", "Disclosures", Disclosures),
        new("trusted-contact", "Trusted contact", TrustedContact),
    ];

    private static IEnumerable<PersonDetailsFact> Name(PersonDetailsAnswer details) =>
    [
        new("First name", details.FirstName),
        new("Middle name", details.MiddleName, false),
        new("Last name", details.LastName),
        new("Suffix", details.Suffix, false),
        new("Other names used", details.OtherNames, false),
        new("Date of birth", InWords(details.DateOfBirth)),
    ];

    private static IEnumerable<PersonDetailsFact> Contact(PersonDetailsAnswer details) =>
    [
        new("Phone", details.Phone),
        new("Home address", InWords(details.HomeAddress), false),
        .. AddressParts(details.HomeAddress),
        new("Mailing address", InWords(details.MailingAddress), false),
    ];

    private static IEnumerable<PersonDetailsFact> Citizenship(PersonDetailsAnswer details)
    {
        yield return new("Citizen of", InWords(PersonChoices.Countries, details.CountryOfCitizenship));
        yield return new("Born in", InWords(PersonChoices.Countries, details.CountryOfBirth));
        yield return new("U.S. status", InWords(PersonChoices.UnitedStatesStatuses, details.UnitedStatesStatus));
        if (details.UnitedStatesStatus is "Visa")
        {
            yield return new("Visa type", details.VisaType);
            yield return new("Visa expires", InWords(details.VisaExpiresOn));
        }

        yield return new("Pays tax in", InWords(PersonChoices.Countries, details.CountryOfTaxResidence));

        // A foreigner may be identified by a passport or another government's ID in its place.
        yield return new(InWords(PersonChoices.TaxIdTypes, details.TaxIdType) ?? "Taxpayer number", Ending(details.TaxIdEnding), IsUnitedStatesPerson(details));
    }

    private static IEnumerable<PersonDetailsFact> GovernmentId(PersonDetailsAnswer details)
    {
        var isNeeded = details.TaxIdEnding is null && !IsUnitedStatesPerson(details);
        yield return new("ID type", InWords(PersonChoices.DocumentTypes, details.DocumentType), isNeeded);
        if (details.DocumentType is not null)
        {
            yield return new("ID number", Ending(details.DocumentNumberEnding));
            yield return new("Issued by", InWords(PersonChoices.Countries, details.DocumentCountry));
            if (details.DocumentType is "DriversLicense" or "StateId")
            {
                yield return new("State", InWords(PersonChoices.States, details.DocumentState));
            }

            yield return new("Issued on", InWords(details.DocumentIssuedOn), false);
            yield return new("Expires on", InWords(details.DocumentExpiresOn));
        }
    }

    private static IEnumerable<PersonDetailsFact> Employment(PersonDetailsAnswer details)
    {
        yield return new("Employment", InWords(PersonChoices.EmploymentStatuses, details.EmploymentStatus));
        if (details.EmploymentStatus is "Employed" or "SelfEmployed")
        {
            var isEmployed = details.EmploymentStatus is "Employed";
            yield return new("Occupation", details.Occupation);
            yield return new("Industry", details.Industry, false);
            yield return new(isEmployed ? "Employer" : "Business name", details.Employer);
            yield return new(isEmployed ? "Employer’s address" : "Business address", InWords(details.EmployerAddress), false);
        }
    }

    private static IEnumerable<PersonDetailsFact> Finances(PersonDetailsAnswer details) =>
    [
        new("Annual income", InWords(PersonChoices.Amounts, details.AnnualIncome)),
        new("Liquid net worth", InWords(PersonChoices.Amounts, details.LiquidNetWorth)),
        new("Total net worth", InWords(PersonChoices.Amounts, details.TotalNetWorth)),
        new("Main source of funds", InWords(PersonChoices.SourcesOfFunds, details.SourceOfFunds)),
        new("Marital status", InWords(PersonChoices.MaritalStatuses, details.MaritalStatus), false),
        new("Dependents", details.Dependents?.ToString(CultureInfo.InvariantCulture), false),
    ];

    private static IEnumerable<PersonDetailsFact> Investing(PersonDetailsAnswer details) =>
    [
        new("Experience with stocks", InWords(PersonChoices.Experience, details.StockExperience)),
        new("Experience with options", InWords(PersonChoices.Experience, details.OptionExperience), false),
        new("Objective", InWords(PersonChoices.Objectives, details.InvestmentObjective)),
        new("Time horizon", InWords(PersonChoices.Horizons, details.TimeHorizon)),
        new("Risk tolerance", InWords(PersonChoices.RiskTolerances, details.RiskTolerance)),
        new("Need for cash", InWords(PersonChoices.LiquidityNeeds, details.LiquidityNeed)),
    ];

    private static IEnumerable<PersonDetailsFact> Disclosures(PersonDetailsAnswer details)
    {
        yield return new("Investing your own money", InWords(details.IsForThemselves));
        yield return new("Works for a broker, an exchange or FINRA", InWords(details.IsBrokerAffiliated));
        if (details.IsBrokerAffiliated is true)
        {
            yield return new("Which firm", details.AffiliatedFirm);
        }

        yield return new("Director, officer or 10% owner", InWords(details.IsControlPerson));
        if (details.IsControlPerson is true)
        {
            yield return new("Which company", details.ControlledCompany);
        }

        yield return new("Senior public office", InWords(details.IsPoliticallyExposed));
        yield return new("Senior public office in the family", InWords(details.IsFamilyPoliticallyExposed));
        if (details.IsPoliticallyExposed is true || details.IsFamilyPoliticallyExposed is true)
        {
            yield return new("Who, and which office", details.PoliticalOffice);
        }
    }

    // A broker must ask for one, but may open the account without.
    private static IEnumerable<PersonDetailsFact> TrustedContact(PersonDetailsAnswer details) =>
    [
        new("First name", details.TrustedContactFirstName, false),
        new("Last name", details.TrustedContactLastName, false),
        new("Relationship", details.TrustedContactRelationship, false),
        new("Phone", details.TrustedContactPhone, false),
        new("Email", details.TrustedContactEmail, false),
        new("Address", InWords(details.TrustedContactAddress), false),
    ];

    // Each part of a home address that is missing, so that the review can name it; the address itself is shown whole.
    private static IEnumerable<PersonDetailsFact> AddressParts(PersonAddressAnswer? address)
    {
        var isAmerican = address?.Country is null or "USA";
        (string Label, string? Answer)[] parts =
        [
            ("Street", address?.Street), ("City", address?.City), .. isAmerican ? [("State", address?.State), ("ZIP code", address?.PostalCode)] : Array.Empty<(string, string?)>(),
        ];
        return parts.Where(part => part.Answer is null).Select(part => new PersonDetailsFact(part.Label, null));
    }

    // Until they say otherwise, they are taken for one, as most will be.
    private static bool IsUnitedStatesPerson(PersonDetailsAnswer details) =>
        details.UnitedStatesStatus is null or "Citizen" or "PermanentResident";

    private static string? InWords(IReadOnlyList<Choice> choices, string? value) => value is null ? null : choices.FirstOrDefault(choice => choice.Value == value)?.Label ?? value;

    private static string? InWords(DateOnly? date) => date?.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));

    private static string? InWords(bool? answer) => answer switch { true => "Yes", false => "No", null => null };

    private static string? InWords(PersonAddressAnswer? address)
    {
        string?[] parts = [address?.Street, address?.Unit, address?.City, $"{address?.State} {address?.PostalCode}".Trim(), address?.Country is "USA" ? null : InWords(PersonChoices.Countries, address?.Country)];
        return string.Join(", ", parts.Where(part => part is { Length: > 0 })) is { Length: > 0 } line ? line : null;
    }

    private static string? Ending(string? ending) => ending is null ? null : $"Ends in {ending}";
}
