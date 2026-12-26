// <copyright file="LedgerAccountsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using TangentAtlas.Web.Ledger;

public class LedgerAccountsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task TheDashboardShowsMembersAndACardForEachStarredPortfolio()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await this.client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

        // Members: the household's top level (the household itself is never shown), each row its kind, name and star;
        // the name opens its page.  No market value (founder, December 26): the card has it.
        Assert.Matches(@"ta-members[\s\S]*?<h2 id=""members-heading"" class=""ta-card-title"">Members</h2>", html);
        Assert.Matches(@"href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"">\s*<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Portfolio""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"" title=""Joe 10"">Joe 10</span>\s*</a>", html);
        Assert.DoesNotContain("ta-member-value", html);
        Assert.Matches(@"<span class=""ta-portfolio-card-worth"" title=""\$1,048,545"">\$1\.05M</span>", html);   // compact, whole dollars on hover
        Assert.Matches(@"class=""ta-member-star"" aria-pressed=""true""\s+aria-label=""Unstar Joe 10""", html);
        Assert.DoesNotContain(">Household<", html);

        // "+ New" asks for a portfolio or an account (New account then asks where it is); each row has its trash can, a
        // portfolio's only when it is empty.
        // "+ New": the short names with their icons, no descriptions (founder, November 28).
        Assert.Matches(@"href=""portfolios/new""><svg class=""ta-icon ""[\s\S]*?</svg>Portfolio</a>", html);
        Assert.Matches(@"href=""accounts/new""><svg class=""ta-icon ""[\s\S]*?</svg>Account</a>", html);
        Assert.Matches(@"href=""charts/new""><svg class=""ta-icon ""[\s\S]*?</svg>Chart</a>", html);
        Assert.DoesNotContain("Updated ", html);   // no "Updated …" line under Members
        Assert.Matches(@"<span class=""ta-member-tools""><button type=""button"" class=""ta-member-star""[^>]*aria-label=""Unstar Joe 10""[\s\S]*?<summary class=""ta-item-menu-button"" aria-label=""Actions for Joe 10""", html);   // the star, then the ⋯ menu

        // The card of the starred portfolio (the person's own favorite; another user's is not theirs), in Ken's layout: its
        // Actual figures alone under their headings, with no name and no temperature bar, and no tall bar of asset classes
        // (founder, December 18).
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "ta-portfolio-card\""));
        Assert.DoesNotContain("aria-label=\"Joe 10: Stocks 88%, Cash 12%\"", html);
        Assert.Contains("<table class=\"ta-perf\">", html);
        Assert.DoesNotContain("<span class=\"ta-stat-title\">Actual</span>", html);
        Assert.DoesNotContain("ta-temperature", html);
        Assert.DoesNotContain("Five Year History", html);
        Assert.DoesNotContain("Since October 15, 2026", html);   // no "since" line (founder, November 27)
        Assert.Contains("class=\"ta-holdings-name ta-card-link\" href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // the whole card opens it
        Assert.Matches(@"title=""Return""><span class=""ta-plan-value"">4\.9%", html);   // under a year: not annualized
        Assert.Matches(@"title=""Sharpe ratio""><span class=""ta-plan-value"">2\.19", html);
        Assert.Matches(@"title=""Worst drop""><span class=""ta-plan-value"">−4\.1%", html);
        Assert.Matches(@"title=""\$1\.00M grew to""><span class=""ta-plan-value"">\$1\.05M", html);

        // Gone for now: the status bar, the greeting, the accounts grouped by type, the tree.
        Assert.DoesNotContain("ta-status-bar", html);
        Assert.DoesNotContain("Hello,", html);
        Assert.DoesNotContain("Linking: coming soon", html);
        Assert.DoesNotContain("ta-tree-portfolio", html);
    }

    [Fact]
    public async Task AHoldingHasItsOwnPageInItsPortfolio()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await this.client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2/holdings/MSFT?currency=USD", TestContext.Current.CancellationToken));

        // The trail ends at the portfolio, then the holding; the cards in the founder's order (December 11): what it is and its
        // alerts; its part of the portfolio and its position; its fundamentals; its trades.
        Assert.Contains("<li><a href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\">Joe 10</a></li><li aria-current=\"page\">MSFT</li>", html);
        Assert.Matches(@"id=""holding-heading""[\s\S]*id=""holding-alerts-heading""[\s\S]*id=""holding-part-heading""[\s\S]*id=""holding-position-heading""[\s\S]*id=""holding-fundamentals-heading""[\s\S]*id=""holding-trades-heading""", html);
        Assert.Matches(@"id=""holding-alerts-heading"" class=""ta-holding-alerts-title"">Alerts</h2>\s*</section>", html);   // empty: no sentence
        Assert.Matches(@"</svg>Restrict</button>", html);
        Assert.Matches(@"<th scope=""row""><a href=""accounts/" + StandInLedger.Account + @""">Play Money[^<]*</a></th>\s*<td>\d", html);
        Assert.Matches(@"class=""ta-holding-ring""[^>]*aria-label=""MSFT is \d+\.\d% of the portfolio", html);
        Assert.Contains("No trades waiting.", html);

        // Its price is the ledger's, with its own time, in New York (founder, December 12: the website has no other price).
        Assert.Matches(@"\$510\.00</span>\s*<span class=""ta-card-sub"">As of November 13, 4:35 pm</span>", html);

        // Its fundamentals, as the vendor reports them (made up here): amounts compact, the exact on hover.
        Assert.Contains("<dt>Sector</dt><dd>Technology</dd>", html);
        Assert.Contains("<dt>Head office</dt><dd>Springfield, IL, United States</dd>", html);
        Assert.Contains("<dt>Market value</dt><dd title=\"$2,345,678,901,234\">$2.35T</dd>", html);
        Assert.Contains("<dt>Shares outstanding</dt><dd title=\"7,430,000,000\">7.43B</dd>", html);
        Assert.Contains("<dt>P/E</dt><dd>31.3</dd>", html);
        Assert.Contains("<dt>Dividend yield</dt><dd>0.75%</dd>", html);
        Assert.Contains("<dt>52-week range</dt><dd>$344.79 – $468.35</dd>", html);
        Assert.Contains("<dt>Next earnings</dt><dd>January 28, 2027</dd>", html);

        // A restricted one says so among its alerts, and offers Unrestrict.
        var restricted = WebUtility.HtmlDecode(await this.client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2/holdings/META", TestContext.Current.CancellationToken));
        Assert.Contains("Restricted: never bought, sold where held.", restricted);
        Assert.Contains("</svg>Unrestrict</button>", restricted);
        Assert.Contains("<dt>Sector</dt><dd>—</dd>", restricted);   // the vendor has none: dashes

        // Not one of its holdings.
        var missing = WebUtility.HtmlDecode(await this.client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2/holdings/ZZZZ", TestContext.Current.CancellationToken));
        Assert.Contains("ZZZZ isn't one of this portfolio's holdings.", missing);
    }

    [Fact]
    public async Task ThePortfolioPageIsTheWorkspace()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await this.client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2", TestContext.Current.CancellationToken));

        Assert.Contains("<ol><li><a href=\"dashboard\">Dashboard</a></li><li aria-current=\"page\">Joe 10</li></ol>", html);   // the trail, no value

        // Members, as on the dashboard: its account, opening the account's page, valued to the dollar, with its star (founder,
        // November 28: any member can be starred); "+ New" offers a chart too.
        Assert.Matches(@"href=""accounts/" + StandInLedger.Account + @""" title=""Play Money Brokerage"">\s*<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Play Money ••0010</span>\s*<span class=""ta-member-value"" title=""\$1,048,545(\.32)?"">\$1\.05M</span>", html);
        Assert.Contains("aria-label=\"Star Play Money ••0010\"", html);
        Assert.Contains("href=\"portfolios/new?parent=4a6f6531-3020-7061-7065-7200000000a2\"", html);
        Assert.Contains("href=\"charts/new?parent=4a6f6531-3020-7061-7065-7200000000a2\"", html);
        Assert.Contains($"href=\"accounts/new?portfolio=4a6f6531-3020-7061-7065-7200000000a2\"", html);

        // Managed as (founder, November 29): the three modes, its own chosen; its risk; no model name, no restricted list
        // (the tiles show it), no base currency (in Settings); Commit Changes, disabled until something changes; then, in
        // target weights, the Securities card under it (founder, December 15), with nothing listed until asked.
        Assert.Matches(@"<option value=""Manual"">Manual</option>\s*<option value=""TargetWeights"" selected(="")?>Target weights</option>\s*<option value=""PersonalIndex"">Personal index</option>", html);
        Assert.DoesNotContain("value=\"AsParent\"", html);   // nothing above it has a mode
        Assert.DoesNotContain("aria-label=\"Volatility target\"", html);   // no dial under target weights (December 2)
        Assert.Contains("Select a holding to set its weight: a share of the whole portfolio, the cash the rest.", html);
        Assert.DoesNotContain("<dt>Model</dt>", html);
        Assert.DoesNotContain("Restricted list", html);
        Assert.DoesNotContain("Base currency", html);
        Assert.Matches(@"id=""managed-heading""[\s\S]*ta-commit[\s\S]*id=""securities-heading"" class=""ta-card-title"">Securities</h2>[\s\S]*class=""ta-securities-search""><svg[^>]*>[\s\S]*?</svg>\s*<input id=""securities-search""[^>]*aria-label=""Search securities""", html);
        Assert.DoesNotContain("securities-screen", html);     // search alone (founder, December 15): no screen, no filters
        Assert.DoesNotContain("Filters", html);
        Assert.DoesNotContain("id=\"securities-results\"", html);

        // META, restricted and not held: a dead tile in Stocks (worth nothing, so last by value); its ⋯ menu offers only
        // Unrestrict (founder, November 28: Restrict and Unrestrict, one or the other; no dragging).
        // A restricted tile (December 1; December 11): faded, its weight, not the word; the "do not" sign in the upper left,
        // where every status is, named for screen readers.
        Assert.Matches(@"class=""ta-holding-tile ta-line-restricted"" title=""META is restricted""[^>]*>\s*<svg class=""ta-severity ta-holding-status ta-holding-status-restricted ta-tile-status""[^>]*aria-label=""Restricted: on this portfolio's restricted list""[\s\S]*?ta-holding-symbol"">META</div>\s*<div class=""ta-holding-shares"">\d+%</div>", html);
        Assert.DoesNotContain("ta-restricted-sign", html);
        Assert.DoesNotContain("<div class=\"ta-holding-shares\">Restricted</div>", html);
        Assert.Matches(@"Actions for META[\s\S]*?</svg>Unrestrict</button>\s*</div>", html);
        Assert.Contains("<summary class=\"ta-item-menu-button\" aria-label=\"Actions for MSFT\"", html);
        Assert.DoesNotContain("Show restricted", html);   // always shown, in the order chosen
        Assert.Matches(@"class=""ta-btn ta-btn-primary ta-commit"" disabled", html);

        // One Holdings card (December 2); by default sorted by value, as icons, not grouped (founder, December 8), so no group
        // headings.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, @"id=""holdings-heading"""));
        Assert.DoesNotContain("class=\"ta-group-label\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ta-class-swatch", html, StringComparison.Ordinal);

        // Sort and View, as File Explorer's (founder, December 8): one word a choice, a dot on each current one; the groupings
        // are None and Asset class (by account waits for more than one broker), and those not supported yet aren't offered.
        var sortMenu = System.Text.RegularExpressions.Regex.Match(html, @"aria-label=""Sort holdings""[\s\S]*?</details>").Value;
        var words = System.Text.RegularExpressions.Regex.Matches(sortMenu, @"role=""menuitemradio"" aria-checked=""(true|false)""[^>]*>([^<]+)</button>")
            .Select(match => (match.Groups[2].Value, match.Groups[1].Value == "true")).ToArray();
        Assert.Equal(
            [("Ticker", false), ("Name", false), ("Weight", false), ("Shares", false), ("Value", true), ("Descending", true), ("Ascending", false), ("None", true), ("Asset class", false)],
            words);
        Assert.Matches(@"aria-label=""Holdings view""[\s\S]*?aria-checked=""true""[^>]*><svg[\s\S]*?</svg>Icons</button>", html);
        Assert.DoesNotContain("<select class=\"ta-input ta-input-small\" aria-label=\"Group holdings by\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("not loaded yet", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Sort Stocks\"", html);
        Assert.Matches(@"ta-holding-symbol"">MSFT</div>\s*<div class=""ta-holding-shares"">54%</div>", html);   // by value: MSFT first
        Assert.Matches(@"Actions for MSFT[\s\S]*?</svg>Remove</button>\s*<button[^>]*><svg[\s\S]*?</svg>Restrict</button>\s*</div>", html);   // target weights: Remove, then Restrict
        Assert.DoesNotContain("draggable=\"true\"", html);

        // Every holding has a menu, Open first (founder, December 11), and a double-click opens it too: its own page in this
        // portfolio.  Cash opens, and is never removed or restricted.
        Assert.Matches(@"Actions for MSFT[\s\S]*?href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2/holdings/MSFT\?currency=USD""><svg[\s\S]*?</svg>Open</a>\s*<button", html);
        Assert.Matches(@"ta-holding-symbol"">MSFT</div>\s*<div class=""ta-holding-shares"">\d+%</div>\s*<button type=""button"" class=""ta-card-link ta-line-open ta-line-select"" aria-pressed=""false"" aria-label=""Select MSFT""[^>]*double-click to open""[^>]*></button>", html);   // under target weights a click selects it for the weight dial (founder, December 24)
        Assert.DoesNotContain("ondblclick", html);
        var cashMenu = System.Text.RegularExpressions.Regex.Match(html, @"Actions for USD[\s\S]*?</details>").Value;
        Assert.Contains("</svg>Open</a>", cashMenu);
        Assert.DoesNotContain("Remove", cashMenu);
        Assert.DoesNotContain("Restrict", cashMenu);

        // First, its card: its name, its value to the penny, its ⋯ (Settings, Delete; no Open: you are on it), and its figures; no bar and no history (the
        // tiles give its holdings).
        Assert.Matches(@"ta-portfolio-card-worth"" title=""\$1,048,545\.32"">\$1\.05M</span><details class=""ta-item-menu "">\s*<summary class=""ta-item-menu-button"" aria-label=""Actions for Joe 10""[\s\S]*?href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2/settings""><svg[\s\S]*?</svg>Settings</a>\s*<button[^>]*><svg[\s\S]*?</svg>Delete</button>[\s\S]*Sharpe ratio", html);
        Assert.DoesNotContain("<polyline", html);
        Assert.DoesNotContain("aria-label=\"Joe 10: Stocks 88%, Cash 12%\"", html);

        var other = WebUtility.HtmlDecode(await this.client.GetStringAsync($"/portfolios/{Guid.NewGuid()}", TestContext.Current.CancellationToken));
        Assert.Contains("Not one of your portfolios", other);
    }

    [Fact]
    public async Task APersonInTwoTenantsSeesTheAccountsOfBoth()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.AlsoInAnotherTenant = true;
        var logged = factory.Logs.Entries.Count;
        try
        {
            var html = WebUtility.HtmlDecode(await this.client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

            // The person has no user row in the second tenant, so the ledger answers 404 to their favorites there: the site
            // shows the tenant without favorites, and says why in the log.
            var noFavorites = Assert.Single(factory.Logs.Since(logged), entry => entry.Level == LogLevel.Warning && entry.Message.Contains("no favorites shown there", StringComparison.Ordinal));
            Assert.StartsWith("The ledger answered 404 to v1/tenants/", noFavorites.Message, StringComparison.Ordinal);

            // The other tenant's account is in no portfolio: a member at the top level.
            Assert.Matches(@"<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Smith Trust</span>", html);
            Assert.Contains($"href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // the Joe 10, in the second tenant
            Assert.Contains("$1,048,545", html);
        }
        finally
        {
            factory.Ledger.AlsoInAnotherTenant = false;
        }
    }

    [Fact]
    public async Task InvestmentsListsTheBrokerageAccount()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await this.client.GetStringAsync("/investments", TestContext.Current.CancellationToken));

        Assert.Contains($"href=\"accounts/{StandInLedger.Account}\"", html);
        Assert.Contains("Play Money Brokerage · ••0010", html);
        Assert.Contains("$1,048,545", html);
        Assert.Contains("4.86%", html);
    }

    [Fact]
    public async Task TheContentsShowAsTilesUntilThePersonChoosesDetails()
    {
        factory.Ledger.IsMember = true;
        var page = $"/accounts/{StandInLedger.Account}";

        var tiles = WebUtility.HtmlDecode(await this.client.GetStringAsync(page, TestContext.Current.CancellationToken));
        Assert.Contains("ta-tiles-grid", tiles);

        // A tile: ticker, shares, price, value, in that order; no weight bar.
        Assert.Matches(@"ta-holding-symbol"">AAPL</div>\s*<div class=""ta-holding-shares"">1,052 shares</div>\s*<div class=""ta-holding-price"">\$342\.10 per share</div>\s*<div class=""ta-holding-value"" title=""\$359,889\.20"">\$360K</div>", tiles);

        // Cash is an asset like any other: its code, its quantity, its price of $1.00, its value.
        Assert.Matches(@"ta-holding-symbol"">USD</div>\s*<div class=""ta-holding-shares"">127,656 shares</div>\s*<div class=""ta-holding-price"">\$1\.00 per share</div>\s*<div class=""ta-holding-value"" title=""\$127,656\.12"">\$128K</div>", tiles);
        Assert.DoesNotContain("ta-drift", tiles);

        var choose = await this.client.GetAsync(ContentsViews.Link(ContentsView.Details, page), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, choose.StatusCode);
        Assert.Equal(page, choose.Headers.Location!.OriginalString);
        var cookie = choose.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(ContentsViews.Cookie, StringComparison.Ordinal));

        using var request = new HttpRequestMessage(HttpMethod.Get, page);
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        var details = WebUtility.HtmlDecode(await (await this.client.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Contains("ta-details-name", details);
        Assert.DoesNotContain("ta-tiles-grid", details);
    }

    [Fact]
    public async Task ALivePageRemembersAViewWithoutLeaving()
    {
        // The live page changes the view in place and posts the choice; the next visit opens that way.
        var choose = await this.client.PostAsync("/contents-view/details", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, choose.StatusCode);
        var cookie = choose.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(ContentsViews.Cookie, StringComparison.Ordinal));
        Assert.StartsWith($"{ContentsViews.Cookie}=Details;", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);

        var unknown = await this.client.PostAsync("/contents-view/sideways", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.False(unknown.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TheViewChoicesWorkBeforeThePageIsLive()
    {
        // Prerendered, each choice is still a link that sets the view and comes back, for the moment before the page is live.
        factory.Ledger.IsMember = true;
        var page = $"/accounts/{StandInLedger.Account}";
        var html = WebUtility.HtmlDecode(await this.client.GetStringAsync(page, TestContext.Current.CancellationToken));

        Assert.Contains($"href=\"{ContentsViews.Link(ContentsView.Details, page)}\"", html);
        Assert.Contains($"href=\"{ContentsViews.Link(ContentsView.Tiles, page)}\"", html);
    }

    [Fact]
    public async Task ChoosingAViewReturnsOnlyToThisSite()
    {
        var response = await this.client.GetAsync("/contents-view/details?returnUrl=" + Uri.EscapeDataString("//evil.example/"), TestContext.Current.CancellationToken);

        Assert.Equal("/dashboard", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task TheAccountsPageShowsItsHoldingsAndPerformance()
    {
        factory.Ledger.IsMember = true;
        var html = await this.client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken);

        Assert.Contains("Play Money", html);
        Assert.DoesNotContain("Paper money", html);                // the name and the number's last four identify it
        Assert.Contains("Invested by the Joe 10 model.", html);
        Assert.Matches(@"class=""ta-status-bar"" aria-label=""Score: Play Money""[\s\S]*?ta-score-value"">2\.19</div>", html);
        Assert.Contains("<polyline", html);        // the account's chart stays, last in its card
        Assert.Contains("$1,048,545", html);       // worth
        Assert.Contains("4.86%", html);            // total return
        Assert.Contains("25.58%", html);           // volatility
        Assert.Contains("2.19", html);             // Sharpe ratio
        Assert.Contains("worst drop 4.15%", html);
        Assert.Contains("AAPL", html);
        Assert.Contains("$359,889.20", html);
        Assert.Contains("USD", html);
        Assert.Contains("<polyline", html);        // the value at each close
        Assert.Contains("Updated November 13, 4:35 PM New York time.", html);
    }

    [Fact]
    public async Task SignedInPagesShowOnlyTheSignedInButtons()
    {
        var html = await this.client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Your net worth", html);
        Assert.DoesNotContain("When the storm hits", html);
        Assert.Contains("href=\"investments\"", html);   // in the menu
        Assert.Contains("Sign out", html);
    }

    [Fact]
    public async Task AnotherAccountIsNotShown()
    {
        factory.Ledger.IsMember = true;
        var html = await this.client.GetStringAsync($"/accounts/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Contains("Not one of your accounts", html);
        Assert.DoesNotContain("AAPL", html);
    }
}
