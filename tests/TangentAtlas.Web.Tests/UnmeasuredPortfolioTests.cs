// <copyright file="UnmeasuredPortfolioTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// A portfolio not measured yet.  A site of its own: a person's live ledger is kept between requests, so a test that
/// changes the stand-in's rows needs a site no other test has loaded.
/// </summary>
public class UnmeasuredPortfolioTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    /// <summary>
    /// Before the ledger has measured a portfolio (its first day), its card says what has been put in so far, from its
    /// accounts, not $0.
    /// </summary>
    [Fact]
    public async Task ACardBeforeItsFirstCloseSaysWhatWasPutIn()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.IsStarred = true;
        factory.Ledger.IsPortfolioMeasured = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("Not measured yet", html);                    // the figures' dashes say so
        Assert.DoesNotContain("<p class=\"ta-caption\">Since", html);
        Assert.Matches(@"title=""\$1\.00M grew to""><span class=""ta-plan-value"">\$1\.05M", html);   // compact (founder, December 11)
    }
}
