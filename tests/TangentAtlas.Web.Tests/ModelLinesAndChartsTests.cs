using System.Security.Claims;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

namespace TangentAtlas.Web.Tests;

/// <summary>
/// Commit Changes as model lines (model-lines-design.md), and charts (founder, November 28): the rows the site writes, and
/// the chart's lines and figures.
/// </summary>
public class ModelLinesAndChartsTests
{
    private static readonly JsonSerializerOptions Json = CreateJson();
    private static readonly Guid ModelId = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Msft = Guid.NewGuid();
    private static readonly Guid Nvda = Guid.NewGuid();

    private static ModelView Joe10(ModelKind kind = ModelKind.FixedWeights, bool inherited = false) =>
        new("Joe 10", kind, CashRule.None, null, null,
        [
            new ModelLineView("MSFT", "USD", AssetClass.Stocks, 0.54m, Msft, 7),
            new ModelLineView("AAPL", "USD", AssetClass.Stocks, 0m, Aapl, 8),
        ], inherited, ModelId);

    private static readonly IReadOnlyDictionary<string, Guid> Listings = new Dictionary<string, Guid>
    {
        ["USD|AAPL"] = Aapl,
        ["USD|MSFT"] = Msft,
        ["USD|NVDA"] = Nvda,
    };

    private static WeightDto WeightOf(LedgerScriptOperation operation) => operation.Row!.Value.Deserialize<WeightDto>(Json)!;

    [Fact]
    public void AnAddedSecurityIsALineWithNoWeightAndARemovedOneALineOfZero()
    {
        var rows = ModelChanges.Build(Joe10(), [new SecurityChoice("NVDA", "NVIDIA", AssetClass.Stocks, "USD")], ["USD|MSFT"], Listings, Guid.NewGuid);

        Assert.Equal(["Update", "Insert"], rows.Select(row => row.Action));
        Assert.Equal((Msft, (decimal?)0m, 7L), (WeightOf(rows[0]).AssetId, WeightOf(rows[0]).Fraction, WeightOf(rows[0]).RowVersion));
        Assert.Equal((Nvda, (decimal?)null), (WeightOf(rows[1]).AssetId, WeightOf(rows[1]).Fraction));
        Assert.Contains("\"fraction\":null", rows[1].Row!.Value.GetRawText(), StringComparison.Ordinal);   // sent, so the ledger stores no weight
    }

    [Fact]
    public void ReAddingALineOfZeroTakesItsZeroAwayAndANewSecurityGetsItsListing()
    {
        var rows = ModelChanges.Build(Joe10(), [new SecurityChoice("AAPL", "Apple", AssetClass.Stocks, "USD"), new SecurityChoice("SMH", "VanEck Semiconductor ETF", AssetClass.Funds, "USD")], [], Listings, Guid.NewGuid);

        Assert.Equal(("Update", Aapl, (decimal?)null), (rows[0].Action, WeightOf(rows[0]).AssetId, WeightOf(rows[0]).Fraction));
        Assert.Equal(["Node", "Asset", "Fund", "Symbol", "Weight"], rows.Skip(1).Select(row => row.Table));
        var symbol = rows[4].Row!.Value.Deserialize<SymbolDto>(Json)!;
        Assert.Equal(("SMH", "USD", symbol.NodeId), (symbol.Code, symbol.Currency, WeightOf(rows[5]).AssetId));

        // A holding removed that the model doesn't name gets a zero of its own; nothing to change writes nothing.
        var zero = ModelChanges.Build(Joe10(), [], ["USD|NVDA"], Listings, Guid.NewGuid).Single();
        Assert.Equal(("Insert", Nvda, (decimal?)0m), (zero.Action, WeightOf(zero).AssetId, WeightOf(zero).Fraction));
        Assert.Empty(ModelChanges.Build(Joe10(), [new SecurityChoice("MSFT", "Microsoft", AssetClass.Stocks, "USD")], ["USD|AAPL"], Listings, Guid.NewGuid));
    }

    [Fact]
    public void OnlyThePortfoliosOwnModelOfFixedWeightsTakesLines()
    {
        Assert.Null(ModelChanges.Problem(Joe10()));
        Assert.Contains("above it", ModelChanges.Problem(Joe10(inherited: true)), StringComparison.Ordinal);
        Assert.Contains("ranking", ModelChanges.Problem(Joe10(ModelKind.ConstantWeightIndex)), StringComparison.Ordinal);
        Assert.NotNull(ModelChanges.Problem(null));
        Assert.Throws<ArgumentException>(() => ModelChanges.Build(Joe10(inherited: true), [], ["USD|MSFT"], Listings, Guid.NewGuid));
    }

    [Fact]
    public void EveryLineStartsAtAMillionFromTheLaterStart()
    {
        // A's first close is October 1, B's October 2: both start at B's, and A's October 2 return is before the start.
        var a = Days(new DateOnly(2026, 10, 1), null, 0.10m, 0.10m, -0.10m);
        var b = Days(new DateOnly(2026, 10, 2), null, 0.05m, 0.05m);
        var picture = Charts.Draw([(Guid.NewGuid(), "A", a), (Guid.NewGuid(), "B", b)], ChartPeriod.All, new DateOnly(2026, 11, 28));

        Assert.Equal((new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 4)), (picture.From, picture.Through));
        Assert.Equal([1_000_000m, 1_100_000m, 990_000m], picture.Lines[0].Points.Select(point => point.Value));
        Assert.Equal([1_000_000m, 1_050_000m, 1_102_500m], picture.Lines[1].Points.Select(point => point.Value));
        Assert.Equal(-0.01m, picture.Lines[0].Figures!.TotalReturn);
        Assert.Equal(0.1025m, picture.Lines[1].Figures!.TotalReturn);
        Assert.True(picture.HasData);
    }

    [Fact]
    public void AWindowStartsLaterAndAMemberWithNoCloseYetHasAnEmptyLine()
    {
        var a = Days(new DateOnly(2026, 1, 1), [.. Enumerable.Repeat<decimal?>(0.001m, 400)]);
        var picture = Charts.Draw([(Guid.NewGuid(), "A", a), (Guid.NewGuid(), "New", [new DayView(new DateOnly(2027, 2, 1), 1m, 1m, null)])], ChartPeriod.OneMonth, new DateOnly(2027, 2, 4));

        Assert.Equal(picture.Through.AddMonths(-1), picture.From);
        Assert.Equal((2, 0), (picture.Lines.Count, picture.Lines[1].Points.Count));
        Assert.Equal("—", Charts.FiguresOf(picture.Lines[1], true)[0].Value);
    }

    [Fact]
    public void WithNothingMeasuredTheChartIsEmptyOverItsWindowEndingToday()
    {
        var today = new DateOnly(2026, 11, 28);
        var picture = Charts.Draw([(Guid.NewGuid(), "New", [])], ChartPeriod.OneYear, today);
        Assert.Equal((new DateOnly(2025, 11, 28), today, false), (picture.From, picture.Through, picture.HasData));
        Assert.Equal(new DateOnly(2025, 12, 31), Charts.Draw([], ChartPeriod.YearToDate, today).From);
        Assert.Null(Charts.Draw([], ChartPeriod.All, today).From);
    }

    [Fact]
    public void AChartsMembersAreChangedRowByRow()
    {
        var (chart, a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var rows = Charts.MembersChange(chart, [(a, 0, 3), (b, 1, 4)], [b, c]);

        Assert.Equal([("Delete", "ChartMember"), ("Update", "ChartMember"), ("Insert", "ChartMember")], rows.Select(row => (row.Action, row.Table)));
        Assert.Equal(3, rows[0].RowVersion);
        Assert.Empty(Charts.MembersChange(chart, [(a, 0, 3)], [a]));

        // A chart's window: its row changed, or a row for a chart made before windows were remembered.
        Assert.Equal(("Update", 9L), (Charts.PeriodChange(chart, ChartPeriod.All, 9).Action, Charts.PeriodChange(chart, ChartPeriod.All, 9).Row!.Value.Deserialize<ChartDto>(Json)!.RowVersion));
        Assert.Equal("Insert", Charts.PeriodChange(chart, ChartPeriod.All, null).Action);
    }

    private static JsonSerializerOptions CreateJson()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return json;
    }

    /// <summary>Closes from a day: the first with no return (the start), then one a day.</summary>
    private static DayView[] Days(DateOnly first, params decimal?[] returns) =>
        [.. returns.Select((value, index) => new DayView(first.AddDays(index), 1m, 0m, value))];
}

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
        var context = lease.NewPortfolioContexts().First();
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

        await lease!.CommitModelAsync(Joe10, [new SecurityChoice("NVDA", "NVIDIA Corporation", AssetClass.Stocks, "USD")], ["USD|AAPL"], cancellationToken);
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
