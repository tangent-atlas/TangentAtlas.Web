// <copyright file="PersonSettingsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>The person's own settings: their picture, and the details an identity check asks for.</summary>
public sealed class PersonSettingsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private const string Details = """{"version":3,"displayName":"Paddy","firstName":"Patricia","lastName":"Example","taxIdType":"Ssn","taxIdEnding":"9999","homeAddress":{"street":"1 Main St","country":"USA"},"isControlPerson":true}""";

    [Fact]
    public async Task ALedgerThatKeepsNoDetailsLeavesThePicture()
    {
        factory.Ledger.Community.Remove("me/details");
        var page = await this.PageAsync("/settings/identity");
        Assert.Contains("Choose a picture", page, StringComparison.Ordinal);
        Assert.DoesNotContain("First name", page, StringComparison.Ordinal);
        Assert.DoesNotContain("settings/finances", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "Display name", "value=\"Paddy\"")]
    [InlineData("identity", "Date of birth", "value=\"Patricia\"")]
    [InlineData("identity", "Taxpayer number", "Ends in 9999")]
    [InlineData("contact", "ZIP code", "value=\"1 Main St\"")]
    [InlineData("employment", "Employment", "Self-employed")]
    [InlineData("finances", "Annual income", "$1 million to $5 million")]
    [InlineData("disclosures", "publicly traded company", "Which company")]
    [InlineData("trusted-contact", "Relationship", "Address")]
    public async Task EachSectionAsksForItsPart(string section, string asked, string shown)
    {
        factory.Ledger.Community["me/details"] = Details;
        var page = await this.PageAsync($"/settings/{section}");
        Assert.Contains(asked, page, StringComparison.Ordinal);
        Assert.Contains(shown, page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name", "Step 1 of 10", "value=\"Patricia\"")]
    [InlineData("contact", "Step 2 of 10", "value=\"1 Main St\"")]
    [InlineData("citizenship", "Step 3 of 10", "Ends in 9999")]
    [InlineData("government-id", "Step 4 of 10", "ID type")]
    [InlineData("employment", "Step 5 of 10", "Self-employed")]
    [InlineData("finances", "Step 6 of 10", "Main source of funds")]
    [InlineData("investing", "Step 7 of 10", "Risk tolerance")]
    [InlineData("disclosures", "Step 8 of 10", "publicly traded company")]
    [InlineData("trusted-contact", "Step 9 of 10", "Relationship")]
    [InlineData("review", "Step 10 of 10", "Still needed: Date of birth")]
    [InlineData("nonsense", "Step 1 of 10", "First name")]
    public async Task TheDialogAsksAStepAtATime(string step, string position, string shown)
    {
        factory.Ledger.Community["me/details"] = Details;
        var page = await this.PageAsync($"/settings/details/{step}");
        var dialog = page[page.IndexOf("<dialog class=\"ta-steps\"", StringComparison.Ordinal)..];
        Assert.Contains(position, dialog, StringComparison.Ordinal);
        Assert.Contains(shown, dialog, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALedgerThatKeepsNoDetailsHasNoDialog()
    {
        factory.Ledger.Community.Remove("me/details");
        Assert.DoesNotContain("ta-steps", await this.PageAsync("/settings/details/name"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheProfileSaysHowFarAlongTheyAre()
    {
        factory.Ledger.Community["me/details"] = """{"version":1,"firstName":"Patricia","lastName":"Example","dateOfBirth":"1980-02-29"}""";
        var page = await this.PageAsync("/settings");
        Assert.Contains("1 of 7 steps", page, StringComparison.Ordinal);
        Assert.Contains("settings/details/contact", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMenuHasTheirDisplayName()
    {
        factory.Ledger.Community["me/details"] = Details;
        var page = await this.PageAsync("/dashboard");
        Assert.Contains("ta-app-person-name\">Paddy", page, StringComparison.Ordinal);
        Assert.DoesNotContain("home page", page, StringComparison.Ordinal);
    }

    private async Task<string> PageAsync(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        return System.Text.RegularExpressions.Regex.Replace(await client.GetStringAsync(path, TestContext.Current.CancellationToken), "\\s*\n\\s*", string.Empty);
    }
}
