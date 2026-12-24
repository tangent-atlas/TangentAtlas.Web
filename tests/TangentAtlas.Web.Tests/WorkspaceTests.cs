// <copyright file="WorkspaceTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>The portfolio workspace: its search, its tiles by asset class, and the dashboard's bar by asset class.</summary>
public class WorkspaceTests
{
    private static readonly SecurityChoice[] Choices =
    [
        new("NVDA", "NVIDIA Corporation", AssetClass.Stocks, "PMD", "semiconductors graphics chips", 55_728m),
        new("AAPL", "Apple Inc.", AssetClass.Stocks, "PMD", "consumer electronics", 50_658m),
        new("AMD", "Advanced Micro Devices Inc.", AssetClass.Stocks, "PMD", "semiconductors processors", 0m),
        new("SMH", "VanEck Semiconductor ETF", AssetClass.Funds, "PMD", null, 0m),
        new("SPY", "SPDR S&P 500 ETF Trust", AssetClass.Funds, "PMD", null, 484_489m),
        new("PMD", "Play Money Dollar", AssetClass.Cash, "PMD"),
    ];

    [Fact]
    public void CashIsNamedAsTheAssetAndEachLineSaysWhichAccountHoldsIt()
    {
        // Founder, December 8: "PMD Brokerage" read as if the account were the asset; it is the Play Money Dollar.  Two lines
        // of the same name are fine: the Account column says where each is.
        var (checking, card) = (Guid.NewGuid(), Guid.NewGuid());
        var portfolio = Of(Cash(checking, "Checking", "USD", "US Dollar", 25_000m), Cash(card, "Mastercard", "USD", "US Dollar", -18_500m));
        var lines = Workspace.Groups(portfolio, [], new HashSet<string>()).SelectMany(group => group.Lines).OrderBy(line => line.AccountLabel, StringComparer.Ordinal).ToArray();
        Assert.Equal([("US Dollar", "Checking"), ("US Dollar", "Mastercard")], lines.Select(line => (line.Name, line.AccountLabel)));
        Assert.Equal(2, lines.Select(line => line.Key).Distinct().Count());
    }

    [Fact]
    public void GroupedByAccountASecurityHeldInTwoIsALineInEachWithItsOwnPart()
    {
        var (schwab, ira) = (Guid.NewGuid(), Guid.NewGuid());
        HoldingView Apple(params HoldingShare[] shares) =>
            new("AAPL", "AAPL", "Apple Inc.", shares.Sum(share => share.Quantity), 300m, shares.Sum(share => share.Value!.Value), 0.75m, null, false, Accounts: shares);
        var portfolio = Of(
            Apple(new HoldingShare(schwab, "Schwab ••0110", 6m, 1_800m), new HoldingShare(ira, "Schwab IRA ••4821", 4m, 1_200m)),
            Cash(schwab, "Schwab ••0110", "USD", "US Dollar", 1_000m, 0.25m));
        var groups = Workspace.Groups(portfolio, [new SecurityChoice("MSFT", "Microsoft", AssetClass.Stocks, "USD")], new HashSet<string>());

        // Not grouped: one AAPL line, held in two accounts.
        var apple = groups.SelectMany(group => group.Lines).Single(line => line.Symbol == "AAPL");
        Assert.Equal(("2 accounts", 10m), (apple.AccountLabel, apple.Quantity));

        // By account: a line in each, its own shares, value and weight; what isn't held yet comes last.
        var sections = HoldingsArrangement.Arrange(groups, HoldingsArrangement.ByAccount, TileSort.Value, descending: true);
        Assert.Equal(["Schwab ••0110", "Schwab IRA ••4821", HoldingsArrangement.NotHeldYet], sections.Select(section => section.Label));
        Assert.Equal([("AAPL", 6m, 1_800m, 0.45m), ("USD", 0m, 1_000m, 0.25m)], sections[0].Lines.Select(line => (line.Symbol, line.Symbol == "USD" ? 0m : line.Quantity, line.Value!.Value, Math.Round(line.Weight!.Value, 2))));
        Assert.Equal([("AAPL", 4m, 1_200m)], sections[1].Lines.Select(line => (line.Symbol, line.Quantity, line.Value!.Value)));
        Assert.Equal(["MSFT"], sections[2].Lines.Select(line => line.Symbol));
    }

    [Fact]
    public void AnExactTickerComesFirstThenATickerThatStartsWithItThenAWordOfTheName()
    {
        Assert.Equal("AMD", SecuritySearch.Find("amd", Choices)[0].Symbol);
        Assert.Equal("SPY", SecuritySearch.Find("spy", Choices)[0].Symbol);
        Assert.Equal(["AAPL", "AMD"], SecuritySearch.Find("a", Choices).Take(2).Select(choice => choice.Symbol));   // ticker prefixes; ties to the larger
        Assert.Equal("AAPL", SecuritySearch.Find("apple", Choices).Single().Symbol);                                // a word of the name
    }

    [Fact]
    public void EveryWordMustMatchTheTickerTheNameTheClassOrTheDescription()
    {
        // "semi": SMH's name, then NVDA and AMD by description, NVDA the larger.
        Assert.Equal(["SMH", "NVDA", "AMD"], SecuritySearch.Find("semi", Choices).Select(choice => choice.Symbol));
        Assert.Equal(["SMH"], SecuritySearch.Find("semi fund", Choices).Select(choice => choice.Symbol));           // both words
        Assert.Equal(["SPY", "SMH"], SecuritySearch.Find("etf", Choices).Select(choice => choice.Symbol));          // the class's words
        Assert.Empty(SecuritySearch.Find("  ", Choices));
        Assert.Empty(SecuritySearch.Find("bitcoin", Choices));
        Assert.Equal(SecuritySearch.MostResults, SecuritySearch.Find("x", Enumerable.Range(0, 20).Select(index => new SecurityChoice($"X{index:00}", "X", AssetClass.Stocks, "PMD"))).Count);
    }

    [Fact]
    public void TheTilesAreByAssetClassCashFirstEachLargestFirst()
    {
        var groups = Workspace.Groups(Joe10(), [], new HashSet<string>());

        Assert.Equal([AssetClass.Cash, AssetClass.Stocks, AssetClass.Funds], groups.Select(group => group.Class));
        Assert.Equal(["NVDA", "AAPL"], groups[1].Lines.Select(line => line.Symbol));
        Assert.Equal(0.6m, groups[0].Share);
        Assert.Equal(0.10m, groups[1].Lines[0].Target);
        Assert.False(groups[0].Lines.Single().IsRemovable);   // cash is the remainder
        Assert.True(groups[1].Lines[0].IsRemovable);
    }

    [Fact]
    public void AnAddedSecurityIsALineWithNoWeightInItsOwnClassAndARemovedOneGoes()
    {
        var removed = new HashSet<string> { Workspace.KeyOf("AAPL", "PMD") };
        var groups = Workspace.Groups(Joe10(), [Choices[2], Choices[0]], removed);

        var stocks = groups.Single(group => group.Class == AssetClass.Stocks);
        Assert.Equal(["NVDA", "AMD"], stocks.Lines.Select(line => line.Symbol));   // NVDA held already: not added twice
        Assert.True(stocks.Lines[1].IsAdded);
        Assert.Equal(0m, stocks.Lines[1].Value);
    }

    [Fact]
    public void ATileSortsByTickerNameSharesOrValueEitherWay()
    {
        var lines = Workspace.Groups(Joe10(), [], new HashSet<string>())[1].Lines;

        Assert.Equal(["AAPL", "NVDA"], Workspace.Sort(lines, TileSort.Ticker, descending: false).Select(line => line.Symbol));
        Assert.Equal(["NVDA", "AAPL"], Workspace.Sort(lines, TileSort.Ticker, descending: true).Select(line => line.Symbol));
        Assert.Equal(["AAPL", "NVDA"], Workspace.Sort(lines, TileSort.Shares, descending: true).Select(line => line.Symbol));
        Assert.Equal(["AAPL", "NVDA"], Workspace.Sort(lines, TileSort.Value, descending: false).Select(line => line.Symbol));
        Assert.True(Workspace.StartsDescending(TileSort.Value));
        Assert.False(Workspace.StartsDescending(TileSort.Name));
    }

    [Fact]
    public void TheDashboardsBarIsByAssetClassInWholePercentCashLast()
    {
        var bar = PortfolioCards.Classes(Joe10());

        Assert.Equal(["Stocks", "Funds", "Cash"], bar.Select(segment => segment.Label));
        Assert.Equal(["30%", "10%", "60%"], bar.Select(segment => segment.Amount));
        Assert.Equal(["ta-class-stocks", "ta-class-funds", "ta-class-cash"], bar.Select(segment => segment.CssClass));
        Assert.Equal(30m, bar[0].Width);
        Assert.Empty(PortfolioCards.Classes(Joe10() with { Holdings = [] }));
    }

    [Fact]
    public void ARestrictedSecurityIsADeadTileInItsPlaceAndOnlyItsOwnPortfolioCanAllowIt()
    {
        var joe10 = Joe10();
        var portfolio = joe10 with
        {
            Restrictions =
            [
                new RestrictionView("Ticker", "NVDA", joe10.PortfolioId, "Joe 10", false),
                new RestrictionView("Ticker", "TSLA", Guid.NewGuid(), "Household", true),
            ],
        };

        var groups = Workspace.Groups(portfolio, [], new HashSet<string>(), classes: new Dictionary<string, AssetClass> { ["TSLA"] = AssetClass.Stocks }, priceOf: (ticker, _) => ticker == "TSLA" ? 410.5m : null);
        var stocks = groups.Single(group => group.Class == AssetClass.Stocks).Lines;

        Assert.Equal(["NVDA", "AAPL", "TSLA"], stocks.Select(line => line.Symbol));   // NVDA, restricted but held, keeps its place
        Assert.True(stocks[0].IsRestricted && stocks[0].CanAllow && !stocks[0].IsRemovable);
        Assert.False(stocks[1].IsRestricted);
        Assert.True(stocks[2].IsRestricted && !stocks[2].CanAllow);                      // a parent's: a hard no here
        Assert.Equal(0m, stocks[2].Value);                                              // restricted and not held
        Assert.Equal(410.5m, stocks[2].Price);                                          // its price all the same, to follow it by
    }

    [Fact]
    public void ARestrictedCompanyOfUnknownClassIsAStockNeverCash()
    {
        var joe10 = Joe10();
        var portfolio = joe10 with { Restrictions = [new RestrictionView("Ticker", "META", joe10.PortfolioId, "Joe 10", false)] };

        // Found on December 1: the class list didn't know META, and the fallback read Cash (the type's default).
        foreach (var classes in new IReadOnlyDictionary<string, AssetClass>?[] { null, new Dictionary<string, AssetClass> { ["SPY"] = AssetClass.Funds } })
        {
            var groups = Workspace.Groups(portfolio, [], new HashSet<string>(), classes: classes);
            Assert.Contains(groups.Single(group => group.Class == AssetClass.Stocks).Lines, line => line.Symbol == "META" && line.IsRestricted);
            Assert.DoesNotContain(groups.Where(group => group.Class == AssetClass.Cash).SelectMany(group => group.Lines), line => line.Symbol == "META");
        }
    }

    [Fact]
    public void TheHouseholdsSecuritiesComeFirstWithTheListsNamesThenTheList()
    {
        SecurityChoice[] household = [new("MSFT", "MSFT", AssetClass.Stocks, "PMD", null, 561_000m), new("PMD", "Play Money Dollar", AssetClass.Cash, "PMD")];
        SecurityChoice[] listed = [new("MSFT", "Microsoft Corporation", AssetClass.Stocks, "PMD", "NASDAQ"), new("MU", "Micron Technology Inc", AssetClass.Stocks, "PMD", "NASDAQ")];

        var merged = SecuritySearch.Merge(household, listed);

        Assert.Equal(["MSFT", "PMD", "MU"], merged.Select(choice => choice.Symbol));
        Assert.Equal("Microsoft Corporation", merged[0].Name);   // the household knew only the ticker
        Assert.Equal(["MSFT", "MU"], SecuritySearch.Find("micro", merged).Select(choice => choice.Symbol));   // held first
        Assert.Equal(["AB", "ABNB"], SecuritySearch.Find("ab", [new("ABNB", "Airbnb Inc", AssetClass.Stocks, "PMD"), new("AB", "AllianceBernstein", AssetClass.Stocks, "PMD")]).Select(choice => choice.Symbol));
    }

    [Fact]
    public void PlayMoneyIsWrittenWithTheDollarSignAndShownWithTheUsFlag()
    {
        Assert.Equal("$", Currencies.Symbol("PMD"));
        Assert.Equal("$", Currencies.Symbol("USD"));
        Assert.Equal("EUR", Currencies.Symbol("EUR"));
        Assert.Equal("$", TangentAtlas.Web.Pictures.PictureLibrary.Letters(TangentAtlas.Web.Pictures.PictureKind.Currency, "PMD"));

        var folder = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, "ticker_icons"));
            Directory.CreateDirectory(Path.Combine(folder.FullName, "forex_icons"));
            File.WriteAllBytes(Path.Combine(folder.FullName, "forex_icons", "USD.png"), [0]);
            var library = new TangentAtlas.Web.Pictures.PictureLibrary(new TangentAtlas.Web.Pictures.PictureOptions { Path = folder.FullName });
            Assert.Equal("/pictures/currency/USD.png", library.Address(TangentAtlas.Web.Pictures.PictureKind.Currency, "PMD"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>A Play Money portfolio worth $1,000,000: NVDA $200,000, AAPL $100,000, SPY $100,000 and $600,000 in cash.</summary>
    [Fact]
    public void AStoredTradesStatusAndItsFailedTradesReachTheLine()
    {
        // Founder, December 9: a status symbol on each line; a failed trade stays, with its line's menu to clear it.
        var failed = Guid.NewGuid();
        var apple = new HoldingView("AAPL", "AAPL", "Apple Inc.", 10m, 300m, 3_000m, 0.75m, null, false, Status: HoldingStatus.Error, FailedTrades: [failed]);
        var lines = Workspace.Groups(Of(apple, Cash(Guid.NewGuid(), "Schwab", "USD", "US Dollar", 1_000m, 0.25m) with { Status = HoldingStatus.Error }), [], new HashSet<string>()).SelectMany(group => group.Lines).ToArray();
        var line = lines.Single(item => item.Symbol == "AAPL");
        Assert.Equal((HoldingStatus.Error, failed), (line.Status, Assert.Single(line.FailedTrades!)));
        Assert.Equal(HoldingStatus.Error, lines.Single(item => item.IsCash).Status);
    }

    [Fact]
    public void BeforeTheRunALineIsOutOfBalanceWhenTheNextRunWouldTradeIt()
    {
        // A pool of $100,000, a band of 0.5% ($500), shares at $100: the target is whole shares, rounded down.
        WorkspaceLine Line(decimal quantity, decimal target) =>
            new("USD|AAA", "AAA", "Aaa", AssetClass.Stocks, "USD", quantity, 100m, quantity * 100m, null, target, false, false);
        Assert.False(Workspace.IsOutOfBalance(Line(100m, 0.1m), 100_000m, 0.005m));    // at its target
        Assert.False(Workspace.IsOutOfBalance(Line(97m, 0.1m), 100_000m, 0.005m));     // 3 shares off: $300, under the band
        Assert.True(Workspace.IsOutOfBalance(Line(95m, 0.1m), 100_000m, 0.005m));      // 5 shares off: $500, the band
        Assert.False(Workspace.IsOutOfBalance(Line(100m, 0.10049m), 100_000m, 0m));    // 100.49 shares rounds down to 100
        Assert.True(Workspace.IsOutOfBalance(Line(0m, 0.1m) with { Value = 0m }, 100_000m, 0.005m));   // not held yet
        Assert.False(Workspace.IsOutOfBalance(Line(0m, 0.1m) with { IsCash = true }, 100_000m, 0.005m));
        Assert.False(Workspace.IsOutOfBalance(Line(50m, 0.1m) with { Target = null }, 100_000m, 0.005m));
    }

    [Fact]
    public void APersonalIndexsTargetIsItsModelsRowExactlyNotScaledAgainByTheThermostat()
    {
        // Founder, December 11: the model holds the weights, and every kind works the same.  The ledger wrote NVDA's row as
        // 10% of the whole portfolio with the thermostat's 50% already in it; the page shows 10%, not 5%.
        var thermostat = new ThermostatView("PMD", 0.5m, 0.3m, new DateOnly(2026, 12, 10), null);
        var model = new ModelView("Joe 10 at 15%", AtlasLedger.Model.ModelKind.ConstantWeightIndex, AtlasLedger.Model.CashRule.None, 0.15m, 10, [new ModelLineView("NVDA", "PMD", AssetClass.Stocks, 0.10m), new ModelLineView("MSFT", "PMD", AssetClass.Stocks, 0.07m)], false, Guid.NewGuid(), [thermostat]);
        var lines = Workspace.Groups(Joe10() with { Model = model }, [], new HashSet<string>()).SelectMany(group => group.Lines).ToDictionary(line => line.Symbol);
        Assert.Equal((0.10m, 0.07m), (lines["NVDA"].Target, lines["MSFT"].Target));   // MSFT not held yet: its row is its target
    }

    [Fact]
    public void ATargetNotHeldYetShowsTheLedgersPrice()
    {
        // Founder, December 18: every security in a position or an allocation has a price, held or not.
        var model = new ModelView("Joe 10", AtlasLedger.Model.ModelKind.FixedWeights, AtlasLedger.Model.CashRule.None, null, null, [new ModelLineView("NVDA", "PMD", AssetClass.Stocks, 0.10m), new ModelLineView("MSFT", "PMD", AssetClass.Stocks, 0.07m)], false);
        var prices = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["MSFT"] = 439.20m, ["AMD"] = 120m };
        decimal? PriceOf(string ticker, string currency) => currency == "PMD" && prices.TryGetValue(ticker, out var price) ? price : null;
        var lines = Workspace.Groups(Joe10() with { Model = model }, [new SecurityChoice("AMD", "Advanced Micro Devices", AssetClass.Stocks, "PMD"), new SecurityChoice("ZZZ", "Unpriced", AssetClass.Stocks, "PMD")], new HashSet<string>(), priceOf: PriceOf)
            .SelectMany(group => group.Lines)
            .ToDictionary(line => line.Symbol);
        Assert.Equal((439.20m, 0m, 0m), (lines["MSFT"].Price, lines["MSFT"].Quantity, lines["MSFT"].Value));
        Assert.Equal(120m, lines["AMD"].Price);
        Assert.Null(lines["ZZZ"].Price);
        Assert.Equal(200m, lines["NVDA"].Price);   // held: its own price, from its holding
    }

    private static HoldingView Cash(Guid accountId, string account, string symbol, string name, decimal amount, decimal? weight = null) =>
        new(symbol, symbol, name, amount, 1m, amount, weight, null, true, symbol, Accounts: [new HoldingShare(accountId, account, amount, amount)]);

    private static PortfolioView Of(params HoldingView[] holdings) =>
        new(Guid.NewGuid(), "Mine", holdings.Sum(holding => holding.MarketValue!.Value), holdings, null, 0m, [], [], false, [], "Mine", false, []);

    private static PortfolioView Joe10() => new(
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
        Model: new ModelView("Joe 10", AtlasLedger.Model.ModelKind.FixedWeights, AtlasLedger.Model.CashRule.None, null, null, [new ModelLineView("NVDA", "PMD", AssetClass.Stocks, 0.10m)], false));
}
