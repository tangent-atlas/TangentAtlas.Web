// <copyright file="ChartAndCommitTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>Stars on any member, charts and Commit Changes, through the person's live ledger and the stand-in.</summary>
public class ChartAndCommitTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task AnAccountIsStarredAndAChartIsMadeWhereAskedUnstarredAndRemembersItsWindow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);

        await lease!.SetFavoriteAsync(account, true, cancellationToken);
        Assert.Contains(lease.View!.Favorites, starred => starred.Account?.AccountId == account);
        Assert.True(lease.View.Accounts.Single(view => view.AccountId == account).IsFavorite);

        // Made at the top level, where "+ New" was chosen, unstarred, comparing the portfolios there; a year's window.
        var context = lease.NewPortfolioContexts()[0];
        var chartId = await lease.CreateChartAsync(new NewChartPlan(context.TenantId, "My benchmark", null, context.HouseholdId, [Joe10]), cancellationToken);
        var chart = Assert.Single(lease.View!.TopCharts);
        Assert.Equal((chartId, "My benchmark", false, ChartPeriod.OneYear), (chart.ChartId, chart.Name, chart.IsFavorite, chart.Period));
        Assert.Equal([Joe10], chart.MemberIds);
        Assert.DoesNotContain(lease.View.Favorites, starred => starred.NodeId == chartId);
        Assert.Equal([Joe10], Charts.ChoicesOf(lease.View, context.HouseholdId).Select(portfolio => portfolio.PortfolioId));

        // Accounts aren't compared, nor portfolios at another level.
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetChartMembersAsync(chartId, [account], cancellationToken));
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetChartMembersAsync(chartId, [Guid.NewGuid()], cancellationToken));
        await lease.SetChartMembersAsync(chartId, [], cancellationToken);
        Assert.Empty(LedgerProjection.FindChart(lease.View, chartId)!.MemberIds);
        await lease.SetChartMembersAsync(chartId, [Joe10], cancellationToken);

        // Its window is remembered on the chart.
        await lease.SetChartPeriodAsync(chartId, ChartPeriod.YearToDate, cancellationToken);
        Assert.Equal(ChartPeriod.YearToDate, LedgerProjection.FindChart(lease.View, chartId)!.Period);
        await lease.SetFavoriteAsync(chartId, true, cancellationToken);

        // Its page draws it, with no message when there's nothing to say.
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/charts/{chartId}", cancellationToken));
        Assert.Contains("Compares", page, StringComparison.Ordinal);
        Assert.Contains("Growth of $1,000,000 from October 15, 2026", page, StringComparison.Ordinal);
        Assert.Matches(@"aria-pressed=""true""[^>]*>YTD<", page);
        Assert.DoesNotContain("Nothing in it yet", page, StringComparison.Ordinal);

        // The dashboard: a card for the account, one for the chart, and the chart among Members.
        var dashboard = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
        Assert.Contains($"href=\"accounts/{account}\"", dashboard, StringComparison.Ordinal);
        Assert.Contains($"href=\"charts/{chartId}\"", dashboard, StringComparison.Ordinal);
        Assert.Contains("Growth of $1,000,000", dashboard, StringComparison.Ordinal);
        Assert.Contains("<span class=\"ta-growth-window\">Year to date</span>", dashboard, StringComparison.Ordinal);   // the window, not its buttons
        Assert.DoesNotContain("ta-growth-period\"", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("ta-growth-table", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("ta-growth-key", dashboard, StringComparison.Ordinal);   // no legend: the chart's page names the lines
        Assert.Matches(@"ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Chart""", dashboard);

        await lease.CloseAsync(chartId, cancellationToken);
        Assert.Empty(lease.View!.TopCharts);
        Assert.DoesNotContain(lease.View.Favorites, starred => starred.NodeId == chartId);
    }

    [Fact]
    public async Task ErrorsAndWarningsHaveACardOfTheirOwnAndAPageAndTheCardsAreDraggedIntoOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);

        // One error and two warnings on the Joe 10's account, and a piece of information, as the ledger's rules would raise them.
        factory.Ledger.Publish(Guid.Parse(StandInLedger.Tenant), new AtlasLedger.Model.LedgerSyncChanges
        {
            Alert = new()
            {
                Rows =
                [
                    new AlertDto { AlertId = Guid.NewGuid(), NodeId = account, Rule = "Demo.Information", Severity = AlertSeverity.Information, Message = "Dividends were paid into the account." },
                    new AlertDto { AlertId = Guid.NewGuid(), NodeId = account, Rule = "Demo.Warning1", Severity = AlertSeverity.Warning, Message = "The account's holdings are out of date.", Detail = "The broker hasn't sent the account's holdings since the close of November 26." },
                    new AlertDto { AlertId = Guid.NewGuid(), NodeId = account, Rule = "Demo.Error", Severity = AlertSeverity.Error, Message = "The broker rejected an order to buy Apple.", Detail = "Play Money Brokerage refused the order to buy 40 AAPL." },
                    new AlertDto { AlertId = Guid.NewGuid(), NodeId = account, Rule = "Demo.Warning2", Severity = AlertSeverity.Warning, Message = "Cash is below the model's minimum." },
                ],
            },
        });
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (lease!.View!.AllAlerts.Count < 4 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.Equal([AlertSeverity.Error, AlertSeverity.Warning, AlertSeverity.Warning, AlertSeverity.Information], lease.View.AllAlerts.Select(alert => alert.Severity));
        Assert.All(lease.View.AllAlerts, alert => Assert.Equal(($"accounts/{account}", "Play Money ••0010"), (alert.Href, alert.Subject)));

        // The dashboard: the first three, an icon and the sentence each, nothing else; the card opens the compliance page.
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var dashboard = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
        Assert.Matches(@"ta-alerts[\s\S]*?href=""compliance""[\s\S]*?ta-severity-error[\s\S]*?The broker rejected an order to buy Apple\.</span>[\s\S]*?ta-severity-warning", dashboard);
        Assert.DoesNotContain("Dividends were paid", dashboard, StringComparison.Ordinal);       // the fourth: on the compliance page
        Assert.DoesNotContain("Play Money Brokerage refused", dashboard, StringComparison.Ordinal);   // the particulars too
        Assert.True(dashboard.IndexOf("ta-alerts", StringComparison.Ordinal) < dashboard.IndexOf("ta-portfolio-card", StringComparison.Ordinal));   // above the cards

        // The compliance page: all of them, by severity, with their particulars and what they're about.
        var compliance = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/compliance", cancellationToken));
        Assert.Matches(@">Errors</h2>[\s\S]*?The broker rejected an order to buy Apple\.[\s\S]*?Play Money Brokerage refused the order to buy 40 AAPL\.[\s\S]*?href=""accounts/[^""]+"">Play Money ••0010</a>[\s\S]*?>Warnings</h2>[\s\S]*?>Information</h2>[\s\S]*?Dividends were paid", compliance);

        // Cleared by the person: off the dashboard, so the fourth is shown; the compliance page keeps it, under Cleared.
        Assert.Contains("aria-label=\"Clear: The broker rejected an order to buy Apple.", dashboard, StringComparison.Ordinal);
        var error = lease.View!.AllAlerts[0];
        await lease.SetSettingAsync(error.NodeId, error.ClearedSetting, error.ClearedValue, cancellationToken);
        dashboard = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
        Assert.DoesNotContain("The broker rejected an order", dashboard, StringComparison.Ordinal);
        Assert.Contains("Dividends were paid", dashboard, StringComparison.Ordinal);
        compliance = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/compliance", cancellationToken));
        Assert.DoesNotContain(">Errors</h2>", compliance, StringComparison.Ordinal);
        Assert.Matches(@">Cleared</h2>[\s\S]*?The broker rejected an order to buy Apple\.", compliance);

        // The ledger raises it again, a new version of the row: it is shown again.
        factory.Ledger.Publish(Guid.Parse(StandInLedger.Tenant), new AtlasLedger.Model.LedgerSyncChanges
        {
            Alert = new() { Rows = [new AlertDto { AlertId = error.AlertId, NodeId = account, Rule = "Demo.Error", Severity = AlertSeverity.Error, Message = error.Message, Detail = "Refused again.", RowVersion = error.RowVersion + 1_000 }] },
        });
        deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (lease.View!.AllAlerts.Count < 4 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.Equal("Refused again.", lease.View.AllAlerts[0].Detail);
        Assert.Empty(lease.View.ClearedAlerts);

        // The cards in the order they're dragged into: the order of the stars.
        await lease.SetFavoriteAsync(account, true, cancellationToken);
        var order = lease.View!.Favorites.Select(starred => starred.NodeId).ToArray();
        Assert.Equal(account, order[^1]);
        await lease.SetFavoriteOrderAsync([.. order.Reverse()], cancellationToken);
        Assert.Equal(order.Reverse(), lease.View!.Favorites.Select(starred => starred.NodeId));
        await lease.SetFavoriteOrderAsync(order, cancellationToken);
        Assert.Equal(order, lease.View!.Favorites.Select(starred => starred.NodeId));
    }

    [Fact]
    public async Task CommitChangesSavesTheAddedAndRemovedAsModelLines()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);

        // Its broker is the Play Money Brokerage, so only a Play Money listing can be added (founder, December 15).
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease!.CommitModelAsync(Joe10, [new SecurityChoice("NVDA", "NVIDIA Corporation", AssetClass.Stocks, "USD")], [], new Dictionary<string, decimal>(), cancellationToken));
        await lease!.CommitModelAsync(Joe10, [new SecurityChoice("NVDA", "NVIDIA Corporation", AssetClass.Stocks, "PMD")], ["USD|AAPL"], new Dictionary<string, decimal>(), cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var body = factory.Ledger.Writes[^1].Body;
            Assert.Contains("\"table\":\"Weight\"", body, StringComparison.Ordinal);
            Assert.Contains("\"code\":\"NVDA\"", body, StringComparison.Ordinal);
        }

        var model = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!;
        Assert.Equal([("MSFT", (decimal?)0.54m), ("AAPL", 0m), ("NVDA", null)], model.Lines.Select(line => (line.Symbol, line.Fraction)));

        // The page shows the line not held yet, with no target, and AAPL with its target of zero until it is sold.
        var groups = Workspace.Groups(LedgerProjection.FindPortfolio(lease.View, Joe10)!, [], new HashSet<string>());
        var stocks = groups.Single(group => group.Class == AssetClass.Stocks).Lines;
        var nvda = stocks.Single(line => line.Symbol == "NVDA");
        Assert.Equal((0m, (decimal?)null, true), (nvda.Quantity, nvda.Target, nvda.IsUnweighted));
        Assert.Equal(0m, stocks.Single(line => line.Symbol == "AAPL").Target);
    }
}
