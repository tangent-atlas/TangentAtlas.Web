// <copyright file="NothingStarredTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// A person who has starred nothing.  A site of its own: the site keeps each person's live ledger between requests, so a
/// test that has already loaded a starred portfolio would show it here.
/// </summary>
public class NothingStarredTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    [Fact]
    public async Task TheDashboardSaysWhereStarredPortfoliosGo()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.IsStarred = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("ta-portfolio-card\"", html);
        Assert.Matches(@"class=""ta-member-star"" aria-pressed=""false""\s+aria-label=""Star Joe 10""", html);
        Assert.DoesNotContain("Star a member", html);   // an empty dashboard says enough (founder, November 28)
        Assert.Contains("href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // still a member
    }
}
