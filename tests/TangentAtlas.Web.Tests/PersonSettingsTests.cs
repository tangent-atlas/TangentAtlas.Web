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
