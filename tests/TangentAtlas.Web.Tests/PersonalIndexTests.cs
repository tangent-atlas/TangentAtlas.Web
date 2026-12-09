// <copyright file="PersonalIndexTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>
/// A personal index from the ledger's rankings (December 1): its members and weights, the tiles its dial sets, and its
/// Five Year History from each quarter's own ranking.
/// </summary>
public class PersonalIndexTests
{
    private static readonly DateOnly March = new(2021, 3, 12);
    private static readonly DateOnly June = new(2021, 6, 11);

    [Fact]
    public void TheMembersAreTheFirstNNotRestrictedWeightedByMarketValue()
    {
        var ranking = Ranking(March, ("A", 600m), ("B", 400m), ("C", 300m), ("D", 200m), ("E", 100m));

        var (members, passed) = PersonalIndex.Members(ranking, 3, new HashSet<string>(["B"]));

        Assert.Equal(["A", "C", "D"], members.Select(member => member.Company.Ticker));   // D takes B's place
        Assert.Equal(["B"], passed.Select(company => company.Ticker));
        Assert.Equal(600m / 1_100m, members[0].Weight);
        Assert.Equal(1m, members.Sum(member => member.Weight));
        Assert.Empty(PersonalIndex.Members(ranking, 0, new HashSet<string>()).Members);
        Assert.Equal(5, PersonalIndex.Members(ranking, 50, new HashSet<string>()).Members.Count);   // no more than ranked
    }

    [Fact]
    public void TheRankingInForceIsTheLatestOnOrBeforeTheDay()
    {
        MarketRankingAnswer[] rankings = [Ranking(June, ("B", 1m)), Ranking(March, ("A", 1m))];

        Assert.Null(PersonalIndex.LatestOn(rankings, March.AddDays(-1)));
        Assert.Equal(March, PersonalIndex.LatestOn(rankings, March)!.RankingDay);
        Assert.Equal(June, PersonalIndex.LatestOn(rankings, new DateOnly(2026, 12, 1))!.RankingDay);
        Assert.Equal(June.AddDays(7), rankings[0].RebalanceDay);   // the third Friday
    }

    [Fact]
    public void TheTilesFollowTheDial()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m), ("AAPL", 200m), ("GOOGL", 100m));
        var portfolio = Portfolio();
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());

        // Two: Microsoft added, NVIDIA kept at its new weight, Apple (held) sold; the fund group untouched.
        var two = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2));
        Assert.Equal(["MSFT", "NVDA", "AAPL"], two.Select(line => line.Symbol));
        Assert.True(two[0].IsAdded && two[0].Target == 400m / 700m);
        Assert.True(!two[1].IsAdded && two[1].Target == 300m / 700m && two[1].Quantity == 1_000m);
        Assert.True(two[2].IsLeaving && two[2].Target == 0m);
        Assert.Contains(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2), group => group.Class == AssetClass.Funds);

        // Four: every company, in rank order.
        Assert.Equal(["MSFT", "NVDA", "AAPL", "GOOGL"], Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 4)).Select(line => line.Symbol));
    }

    [Fact]
    public void NoCompaniesAndNoneHeldIsNoStocksCardAndTheFirstTurnBringsOne()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m));
        var cash = Portfolio() with { Holdings = [.. Portfolio().Holdings.Where(holding => holding.IsCash)] };
        var groups = Workspace.Groups(cash, [], new HashSet<string>());

        Assert.DoesNotContain(PersonalIndexTiles.Groups(cash, groups, ranking, 0), group => group.Class == AssetClass.Stocks);
        var one = Stocks(PersonalIndexTiles.Groups(cash, groups, ranking, 1));
        Assert.Equal(["MSFT"], one.Select(line => line.Symbol));
        Assert.Equal(1m, one[0].Target);
    }

    [Fact]
    public void ARestrictedCompanyKeepsItsPlaceUnderItsSignAndTheNextTakesItsPlace()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m), ("AAPL", 200m), ("GOOGL", 100m));
        var portfolio = Portfolio() with { Restrictions = [new RestrictionView("Ticker", "MSFT", Guid.NewGuid(), "Joe 10", false)] };
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());

        var lines = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2));

        Assert.Equal(["MSFT", "NVDA", "AAPL"], lines.Select(line => line.Symbol));
        Assert.True(lines[0].IsRestricted);
        Assert.Equal(300m / 500m, lines[1].Target);
        Assert.False(lines[2].IsLeaving);   // Apple took Microsoft's place
    }

    [Fact]
    public void TheHistoryHoldsEachQuartersOwnCompaniesNeverTodaysLookedBack()
    {
        // A rose 1% a day, B fell 1%: A led in March, B in June.  The index of one holds A until June's rebalance, then B.
        MarketRankingAnswer[] rankings = [Ranking(March, ("A", 300m), ("B", 100m)), Ranking(June, ("B", 300m), ("A", 100m))];
        var data = Data(("A", 0.01), ("B", -0.01));

        var returns = PersonalIndexHistory.Returns(rankings, data, 1, new HashSet<string>())!;

        Assert.All(returns.Where(day => day.Date > March.AddDays(7) && day.Date <= June.AddDays(7)), day => Assert.Equal(0.01, day.Return, 12));
        Assert.All(returns.Where(day => day.Date > June.AddDays(7)), day => Assert.Equal(-0.01, day.Return, 12));
        Assert.Equal(["A", "B"], PersonalIndexHistory.Tickers(rankings, 1, new HashSet<string>(), DateOnly.FromDayNumber(data.From)));

        // Restricting A holds B throughout.
        Assert.All(PersonalIndexHistory.Returns(rankings, data, 1, new HashSet<string>(["A"]))!, day => Assert.Equal(-0.01, day.Return, 12));
    }

    [Fact]
    public void TheHistoryWeightsByMarketValueAtTheRebalance()
    {
        // Flat in the week between ranking and rebalance, so the weights are the ranking's: three to one.
        MarketRankingAnswer[] rankings = [Ranking(March, ("A", 300m), ("B", 100m))];
        var data = Data(March.AddDays(7), ("A", 0.02), ("B", -0.02));

        var returns = PersonalIndexHistory.Returns(rankings, data, 2, new HashSet<string>())!;

        Assert.All(returns.Where(day => day.Date > March.AddDays(7)), day => Assert.Equal((0.75 * 0.02) + (0.25 * -0.02), day.Return, 12));
    }

    [Fact]
    public void TheHistoryIsDashesUntilTheRankingsReachBackAndWithNoCompanies()
    {
        var data = Data(("A", 0.01));

        Assert.Null(PersonalIndexHistory.Run([Ranking(June, ("A", 1m))], data, 1, new HashSet<string>(), 0.15m));    // starts after the five years do
        Assert.Null(PersonalIndexHistory.Run([Ranking(March, ("A", 1m))], data, 0, new HashSet<string>(), 0.15m));
        var history = PersonalIndexHistory.Run([Ranking(March, ("A", 1m))], data, 1, new HashSet<string>(), 0.15m)!;
        Assert.Null(history.Problem);
        Assert.NotEqual("—", FiveYearHistory.Figures(history)[4].Value);
        Assert.Matches(@"^[A-Z][a-z]+ \d{1,2}, \d{4} – [A-Z][a-z]+ \d{1,2}, \d{4}$", FiveYearHistory.Period(history));   // the heading's hover
    }

    [Fact]
    public void WithAReserveThatMovesTheHistoryBlendsAsTheLedgerTradesOrIsDashes()
    {
        // A moves 2% a day each way; BIL a hundredth of a percent; TLT 1.5% with A (about 24% a year).
        var days = Enumerable.Range(0, 250).Select(new DateOnly(2021, 1, 4).AddDays).Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToArray();
        TickerReturns Zigzag(double step) => new([.. days.Select(day => day.DayNumber)], [.. days.Select((_, index) => index % 2 == 0 ? step : -step)]);
        var data = new PreviewData(new DateOnly(2021, 4, 1).DayNumber, days[^1].DayNumber, 21, [[days[0].DayNumber, 0.01]], new Dictionary<string, TickerReturns> { ["A"] = Zigzag(0.02), ["BIL"] = Zigzag(0.0001), ["TLT"] = Zigzag(0.015) }, []);
        MarketRankingAnswer[] rankings = [Ranking(March, ("A", 1m))];

        var cash = PersonalIndexHistory.Run(rankings, data, 1, new HashSet<string>(), 0.15m)!;
        var bills = PersonalIndexHistory.Run(rankings, data, 1, new HashSet<string>(), 0.15m, "BIL")!;
        Assert.Null(bills.Problem);
        Assert.InRange(bills.AverageInvested!.Value, cash.AverageInvested!.Value - 0.01m, cash.AverageInvested!.Value + 0.01m);

        // No blend of A and TLT gets to 5%: dashes, and why.
        var longBonds = PersonalIndexHistory.Run(rankings, data, 1, new HashSet<string>(), 0.05m, "TLT")!;
        Assert.StartsWith("No blend of the stocks and TLT", longBonds.Problem, StringComparison.Ordinal);
        Assert.Equal("—", FiveYearHistory.Figures(longBonds)[4].Value);
        Assert.Null(FiveYearHistory.Period(longBonds));

        // A reserve whose returns aren't loaded yet shows nothing yet.
        Assert.Null(PersonalIndexHistory.Run(rankings, data, 1, new HashSet<string>(), 0.15m, "SGOV"));
    }

    private static MarketRankingAnswer Ranking(DateOnly day, params (string Ticker, decimal Value)[] companies) =>
        new(day, day, [.. companies.Select((company, index) => new RankedCompanyAnswer(index + 1, company.Ticker, company.Ticker, "NASDAQ", company.Value))]);

    /// <summary>Weekday returns from January to September 2021 (optionally zero through a day); the five years start April 1.</summary>
    private static PreviewData Data(params (string Ticker, double Daily)[] tickers) => Data(null, tickers);

    private static PreviewData Data(DateOnly? flatBefore, params (string Ticker, double Daily)[] tickers)
    {
        var days = Enumerable.Range(0, 250).Select(new DateOnly(2021, 1, 4).AddDays).Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToArray();
        return new PreviewData(
            new DateOnly(2021, 4, 1).DayNumber,
            days[^1].DayNumber,
            21,
            [[days[0].DayNumber, 0.01]],
            tickers.ToDictionary(ticker => ticker.Ticker, ticker => new TickerReturns([.. days.Select(day => day.DayNumber)], [.. days.Select(day => flatBefore is { } flat && day <= flat ? 0 : ticker.Daily)])),
            []);
    }

    private static List<WorkspaceLine> Stocks(IReadOnlyList<WorkspaceGroup> groups) => [.. groups.Single(group => group.Class == AssetClass.Stocks).Lines];

    /// <summary>NVDA and AAPL held, SPY and cash beside them.</summary>
    private static PortfolioView Portfolio() => new(
        Guid.NewGuid(),
        "Joe 10",
        1_000_000m,
        [
            new HoldingView("NVDA", "NVDA", "NVIDIA Corporation", 1_000m, 200m, 200_000m, 0.2m, null, false, "PMD", 1m, AssetClass.Stocks),
            new HoldingView("AAPL", "AAPL", "Apple Inc.", 2_000m, 50m, 100_000m, 0.1m, null, false, "PMD", 1m, AssetClass.Stocks),
            new HoldingView("SPY", "SPY", "SPDR S&P 500 ETF Trust", 150m, 666.67m, 100_000m, 0.1m, null, false, "PMD", 1m, AssetClass.Funds),
            new HoldingView("Play Money", "PMD", "Play Money Dollar", 600_000m, 1m, 600_000m, 0.6m, null, true, "PMD"),
        ],
        null,
        1_000_000m,
        [],
        [],
        true,
        [],
        "Joe 10",
        false,
        [],
        Currency: "PMD",
        BaseCurrency: "PMD",
        Model: new ModelView("Joe 10", AtlasLedger.Model.ModelKind.ConstantWeightIndex, AtlasLedger.Model.CashRule.None, null, 2, [], false));
}
