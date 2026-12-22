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
    public void SwitchingFromSizeToQualityChangesTheWholeUniverse()
    {
        // Founder, December 16: with 3 companies, Size holds the 3 largest; Quality the 3 most profitable (the ledger's
        // TA500Q ranking, in its own order), each still weighted by its market value.
        var size = Ranking(March, ("AAPL", 4_000m), ("MSFT", 3_500m), ("NVDA", 3_000m), ("AMZN", 2_000m), ("MA", 500m));
        var quality = Ranking(March, ("MA", 500m), ("NVDA", 3_000m), ("AAPL", 4_000m), ("MSFT", 3_500m), ("AMZN", 2_000m));
        var none = new HashSet<string>();

        Assert.Equal(["AAPL", "MSFT", "NVDA"], PersonalIndex.Members(size, 3, none).Members.Select(member => member.Company.Ticker));
        var (members, _) = PersonalIndex.Members(quality, 3, none);
        Assert.Equal(["MA", "NVDA", "AAPL"], members.Select(member => member.Company.Ticker));
        Assert.Equal(500m / 7_500m, members[0].Weight);
    }

    [Fact]
    public void TheRankingInForceIsTheLatestWhoseRebalanceHasClosedAsTheLedgerTradesIt()
    {
        // Founder, December 11: the website and the ledger agree at all times.  A ranking takes effect at its rebalance's close
        // (4:00 pm in New York, a week after its ranking day); until then the one before stays in force.
        MarketRankingAnswer[] rankings = [Ranking(June, ("B", 1m)), Ranking(March, ("A", 1m))];
        var marchClose = new DateTimeOffset(2021, 3, 19, 20, 0, 0, TimeSpan.Zero);   // 4:00 pm EDT
        var juneClose = new DateTimeOffset(2021, 6, 18, 20, 0, 0, TimeSpan.Zero);

        Assert.Null(PersonalIndex.InForce(rankings, March.ToDateTime(TimeOnly.MinValue)));   // ranked, not yet in force
        Assert.Null(PersonalIndex.InForce(rankings, marchClose.AddMinutes(-1)));
        Assert.Equal(March, PersonalIndex.InForce(rankings, marchClose)!.RankingDay);
        Assert.Equal(March, PersonalIndex.InForce(rankings, juneClose.AddMinutes(-1))!.RankingDay);   // June's ranked, March's in force
        Assert.Equal(June, PersonalIndex.InForce(rankings, juneClose)!.RankingDay);
        Assert.Equal(June.AddDays(7), rankings[0].RebalanceDay);   // the third Friday
    }

    [Fact]
    public void ATargetIsAShareOfTheWholePortfolio()
    {
        // Founder, December 11: 25% of the stocks with half the portfolio in stocks is a target of 12.5%, what its value over
        // the whole portfolio's would be.  No exceptions.  Weighted by each company's value at the rebalance.
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m), ("AAPL", 200m), ("GOOGL", 100m));
        var portfolio = Portfolio();
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());

        var half = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 4, 0.5m));
        var grown = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 4, 0.5m, company => company.Ticker == "GOOGL" ? 400m : company.MarketValue));
        var unknown = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 4, null));

        Assert.Equal([0.2m, 0.15m, 0.1m, 0.05m], half.Select(line => line.Target));
        Assert.Equal(0.5m, half.Sum(line => line.Target));
        Assert.Equal(0.5m * 400m / 1_300m, grown.Single(line => line.Symbol == "GOOGL").Target);
        Assert.All(unknown, line => Assert.Null(line.Target));
    }

    [Fact]
    public void TheTilesFollowTheDial()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m), ("AAPL", 200m), ("GOOGL", 100m));
        var portfolio = Portfolio();
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());

        // Two: Microsoft added, NVIDIA kept at its new weight, Apple (held) sold; the fund group untouched.
        var two = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2, 1m));
        Assert.Equal(["MSFT", "NVDA", "AAPL"], two.Select(line => line.Symbol));
        Assert.True(two[0].IsAdded && two[0].Target == 400m / 700m);
        Assert.True(!two[1].IsAdded && two[1].Target == 300m / 700m && two[1].Quantity == 1_000m);
        Assert.True(two[2].IsLeaving && two[2].Target == 0m);
        Assert.Contains(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2, 1m), group => group.Class == AssetClass.Funds);

        // Four: every company, in rank order.
        Assert.Equal(["MSFT", "NVDA", "AAPL", "GOOGL"], Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 4, 1m)).Select(line => line.Symbol));
    }

    [Fact]
    public void NoCompaniesAndNoneHeldIsNoStocksCardAndTheFirstTurnBringsOne()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m));
        var cash = Portfolio() with { Holdings = [.. Portfolio().Holdings.Where(holding => holding.IsCash)] };
        var groups = Workspace.Groups(cash, [], new HashSet<string>());

        Assert.DoesNotContain(PersonalIndexTiles.Groups(cash, groups, ranking, 0, 1m), group => group.Class == AssetClass.Stocks);
        var one = Stocks(PersonalIndexTiles.Groups(cash, groups, ranking, 1, 1m));
        Assert.Equal(["MSFT"], one.Select(line => line.Symbol));
        Assert.Equal(1m, one[0].Target);
    }

    [Fact]
    public void CommittedACompanyNotHeldIsATargetOutOfBalanceNotAnAdd()
    {
        // A new household in cash commits a personal index of two (addendum-10, December 9: committed changes show as Target
        // until bought; before the run, a line the run will trade shows Out of balance).
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m));
        var cash = Portfolio() with { Holdings = [.. Portfolio().Holdings.Where(holding => holding.IsCash)] };
        var groups = Workspace.Groups(cash, [], new HashSet<string>());
        var prices = new Dictionary<string, decimal> { ["MSFT"] = 400m, ["NVDA"] = 150m };

        var pending = Stocks(PersonalIndexTiles.Groups(cash, groups, ranking, 2, 1m));
        var committed = Stocks(PersonalIndexTiles.Groups(cash, groups, ranking, 2, 1m, committedPrice: ticker => prices.GetValueOrDefault(ticker)));

        Assert.All(pending, line => Assert.True(line.IsAdded && line.Status == HoldingStatus.OutOfBalance));   // founder, December 13: an add is a purchase
        Assert.All(committed, line => Assert.True(!line.IsAdded && line.Status == HoldingStatus.OutOfBalance));
        Assert.Equal([400m, 150m], committed.Select(line => line.Price));
        Assert.Equal(400m / 700m, committed[0].Target);

        // Held and sold out of the index (Apple) is out of balance too, once committed; and as the dial turns, before Commit
        // Changes (founder, December 12: the weight goes to zero and the sync sign comes on, by the same rule).
        var portfolio = Portfolio();
        var held = Stocks(PersonalIndexTiles.Groups(portfolio, Workspace.Groups(portfolio, [], new HashSet<string>()), ranking, 2, 1m, committedPrice: ticker => prices.GetValueOrDefault(ticker)));
        var turning = Stocks(PersonalIndexTiles.Groups(portfolio, Workspace.Groups(portfolio, [], new HashSet<string>()), ranking, 2, 1m));
        Assert.Equal(HoldingStatus.OutOfBalance, held.Single(line => line.Symbol == "AAPL").Status);
        Assert.Equal((0m, HoldingStatus.OutOfBalance), (turning.Single(line => line.Symbol == "AAPL").Target!.Value, turning.Single(line => line.Symbol == "AAPL").Status!.Value));
    }

    [Fact]
    public void ASaleUnderTheBandIsOutOfSyncWhileARebalanceIsComing()
    {
        // Founder, December 12: BAC, $4,941 under a band of $5,021, showed no sign when the dial dropped it, though the ledger
        // would sell it: committing rewrites the weights and makes the next close a rebalance, at which every holding trades to
        // its weight, whatever the band.  Here Apple, $100,000 of $1,000,000, under a band of 20%.
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m));
        var wide = Portfolio() with { Model = Portfolio().Model! with { Band = 0.2m } };
        var groups = Workspace.Groups(wide, [], new HashSet<string>());
        var prices = new Dictionary<string, decimal> { ["MSFT"] = 400m, ["NVDA"] = 200m };
        var saturday = new DateTimeOffset(2026, 12, 12, 17, 0, 0, TimeSpan.Zero);   // noon in New York
        HoldingStatus? Apple(PortfolioView portfolio, bool committed, DateTimeOffset now) =>
            Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2, 1m, committedPrice: committed ? ticker => prices.GetValueOrDefault(ticker) : null, now: now)).Single(line => line.Symbol == "AAPL").Status;

        Assert.Equal(HoldingStatus.OutOfBalance, Apple(wide, false, saturday));   // the dial turned: committing rebalances
        Assert.Null(Apple(wide, true, saturday));   // committed long ago: the band stands
        Assert.Equal(HoldingStatus.OutOfBalance, Apple(wide with { Model = wide.Model! with { RebalanceDay = new DateOnly(2026, 12, 14) } }, true, saturday));   // Monday's close rebalances
        Assert.Null(Apple(wide with { Model = wide.Model! with { RebalanceDay = new DateOnly(2026, 12, 11) } }, true, saturday));   // Friday's has run
    }

    [Fact]
    public void ThePageSaysWhenAPortfolioWithSyncSignsRebalances()
    {
        // December 21: the thermostat measured again at the close and set the next day's rebalance; the signs looked like a failed run.
        var model = Portfolio().Model! with { RebalanceDay = new DateOnly(2026, 12, 22) };
        var evening = new DateTimeOffset(2026, 12, 21, 22, 10, 0, TimeSpan.Zero);   // 5:10 pm in New York
        var lateEvening = new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero);   // still the 21st in New York
        var line = Workspace.Groups(Portfolio(), [], new HashSet<string>()).SelectMany(group => group.Lines).First();
        WorkspaceLine[] waiting = [line with { Status = HoldingStatus.OutOfBalance }];
        WorkspaceLine[] settled = [line with { Status = null }];

        Assert.Equal("Rebalances tomorrow at the close.", Workspace.RebalanceNote(model, waiting, evening));
        Assert.Equal("Rebalances tomorrow at the close.", Workspace.RebalanceNote(model, waiting, lateEvening));
        Assert.Equal("Rebalances today at the close.", Workspace.RebalanceNote(model, waiting, evening.AddHours(20)));   // 1:10 pm on the day
        Assert.Equal("Rebalances on Monday, December 28 at the close.", Workspace.RebalanceNote(model with { RebalanceDay = new DateOnly(2026, 12, 28) }, waiting, evening));
        Assert.Null(Workspace.RebalanceNote(model, waiting, evening.AddDays(1)));   // its close has passed
        Assert.Null(Workspace.RebalanceNote(model, settled, evening));   // nothing waits for it
        Assert.Null(Workspace.RebalanceNote(model with { RebalanceDay = null }, waiting, evening));
        Assert.Null(Workspace.RebalanceNote(null, waiting, evening));
    }

    [Fact]
    public void TheCashIsOutOfSyncWhenTheRunTradesInItsCurrency()
    {
        // Founder, December 13: turning the volatility target, the cash shows the sign; every trade is paid from it or into it.
        // NVDA two parts to Apple's one: at 30% in stocks, exactly the 1,000 and 2,000 shares held.
        var ranking = Ranking(March, ("NVDA", 200m), ("AAPL", 100m));
        var portfolio = Portfolio();
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());
        HoldingStatus? Cash(decimal invested) =>
            PersonalIndexTiles.Groups(portfolio, groups, ranking, 2, invested).SelectMany(group => group.Lines).Single(line => line.IsCash).Status;

        Assert.Null(Cash(0.3m));   // nothing to trade
        Assert.Equal(HoldingStatus.OutOfBalance, Cash(0.45m));   // more in stocks: bought with the cash
        Assert.Equal(HoldingStatus.OutOfBalance, Cash(0.15m));   // less: sold into it
    }

    [Fact]
    public void ARestrictedCompanyKeepsItsPlaceUnderItsSignAndTheNextTakesItsPlace()
    {
        var ranking = Ranking(March, ("MSFT", 400m), ("NVDA", 300m), ("AAPL", 200m), ("GOOGL", 100m));
        var portfolio = Portfolio() with { Restrictions = [new RestrictionView("Ticker", "MSFT", Guid.NewGuid(), "Joe 10", false)] };
        var groups = Workspace.Groups(portfolio, [], new HashSet<string>());

        var lines = Stocks(PersonalIndexTiles.Groups(portfolio, groups, ranking, 2, 1m));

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

        var periods = PersonalIndexHistory.Periods(rankings, data, 1, new HashSet<string>())!;

        Assert.Equal([(March.AddDays(7), "A"), (June.AddDays(7), "B")], periods.Select(period => (period.Start, period.Values.Keys.Single())));
        Assert.Equal(["A", "B"], PersonalIndexHistory.Tickers(rankings, 1, new HashSet<string>(), DateOnly.FromDayNumber(data.From)));

        // Restricting A holds B throughout.
        Assert.All(PersonalIndexHistory.Periods(rankings, data, 1, new HashSet<string>(["A"]))!, period => Assert.Equal("B", period.Values.Keys.Single()));
    }

    [Fact]
    public void TheHistoryWeightsByMarketValueAtTheRebalance()
    {
        // Flat in the week between ranking and rebalance, so the weights are the ranking's: three to one.
        MarketRankingAnswer[] rankings = [Ranking(March, ("A", 300m), ("B", 100m))];
        var data = Data(March.AddDays(7), ("A", 0.02), ("B", -0.02));

        var period = PersonalIndexHistory.Periods(rankings, data, 2, new HashSet<string>())!.Single();

        Assert.Equal((0.75m, 0.25m), (period.Values["A"], period.Values["B"]));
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
