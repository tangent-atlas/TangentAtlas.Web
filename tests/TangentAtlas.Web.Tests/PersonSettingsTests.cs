// <copyright file="PersonSettingsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Community;

/// <summary>The person's own settings: their picture, and the details an identity check asks for.</summary>
public sealed class PersonSettingsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private const string Details = """{"version":3,"firstName":"Patricia","lastName":"Example","taxIdType":"Ssn","taxIdEnding":"9999","homeAddress":{"street":"1 Main St","country":"USA"},"isControlPerson":true}""";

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
    public async Task TheProfileAndTheMenuHaveTheirDisplayName()
    {
        factory.Ledger.Community["me/profile"] = """{"profileId":"30000000-0000-0000-0000-000000000003","displayName":"Paddy","avatarId":null}""";
        var profile = await this.PageAsync("/settings");
        Assert.Contains("value=\"Paddy\"", profile, StringComparison.Ordinal);
        Assert.Contains("the name others see", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("broker", profile[profile.IndexOf("<h1", StringComparison.Ordinal)..], StringComparison.OrdinalIgnoreCase);
        var page = await this.PageAsync("/dashboard");
        Assert.Contains("ta-app-person-name\">Paddy", page, StringComparison.Ordinal);
        Assert.DoesNotContain("home page", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheNameTheySignedUpWithBecomesTheirDisplayName()
    {
        factory.Ledger.Community.Remove("me/profile");
        var changes = new List<string>();
        factory.Ledger.OnCommunityChange = request =>
        {
            changes.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            return Answer(HttpStatusCode.OK, """{"profileId":"30000000-0000-0000-0000-000000000003","displayName":"Pat Lee","avatarId":null}""");
        };
        var self = await this.SelfAsync("Pat Lee");
        Assert.Equal("Pat Lee", self.DisplayName);
        Assert.Null(self.DisplayNameProblem);
        Assert.Equal(["PUT /v1/me/profile"], changes);
    }

    [Theory]
    [InlineData("unknown", null)]
    [InlineData("Pat Lee", "Paddy")]
    public async Task NoNameOrOneAlreadyChosenLeavesTheLedgerAlone(string signedUpWith, string? chosen)
    {
        factory.Ledger.Community.Remove("me/profile");
        if (chosen is not null)
        {
            factory.Ledger.Community["me/profile"] = $$"""{"profileId":"30000000-0000-0000-0000-000000000003","displayName":"{{chosen}}","avatarId":null}""";
        }

        factory.Ledger.OnCommunityChange = _ => throw new InvalidOperationException("Nothing should change.");
        Assert.Equal(chosen, (await this.SelfAsync(signedUpWith)).DisplayName);
    }

    [Fact]
    public async Task ANameSomeoneElseHasIsExplained()
    {
        factory.Ledger.Community.Remove("me/profile");
        factory.Ledger.OnCommunityChange = _ => Answer(HttpStatusCode.Conflict, """{"detail":"Someone has that name."}""");
        var self = await this.SelfAsync("Pat Lee");
        Assert.Null(self.DisplayName);
        Assert.Equal("Someone has that name.", self.DisplayNameProblem);
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private async Task<PublicSelf> SelfAsync(string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var self = scope.ServiceProvider.GetRequiredService<PublicSelf>();
        await self.LoadAsync(new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", "x"), new Claim("name", name), new Claim("email", "pat@example.com")], "test")));
        return self;
    }

    private async Task<string> PageAsync(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        return System.Text.RegularExpressions.Regex.Replace(await client.GetStringAsync(path, TestContext.Current.CancellationToken), "\\s*\n\\s*", string.Empty);
    }
}
