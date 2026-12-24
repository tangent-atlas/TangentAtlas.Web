// <copyright file="NewPersonTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;

/// <summary>Someone who has just signed up: their pages ask the ledger for a household, once, and offer them their first choice.</summary>
public class NewPersonTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    [Fact]
    public async Task TheyGetAHouseholdAndAChoiceOfHowToInvest()
    {
        var ledger = factory.Ledger;
        (ledger.IsMember, ledger.IsNew) = (false, true);
        var asked = new List<string>();
        ledger.OnCommunityChange = request =>
        {
            asked.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            ledger.IsMember = true;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        };

        var client = factory.CreateClient();
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));
        Assert.Contains("Invest your first $1,000,000", html, StringComparison.Ordinal);
        Assert.Contains(">Personal index</span>", html, StringComparison.Ordinal);
        Assert.Contains(">Target weights</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Manual</span>", html, StringComparison.Ordinal);

        await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Equal("PUT /v1/me/household", Assert.Single(asked));
    }
}
