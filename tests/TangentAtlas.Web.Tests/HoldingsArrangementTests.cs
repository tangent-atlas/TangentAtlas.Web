// <copyright file="HoldingsArrangementTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>
/// The portfolio page's one Holdings card (founder, December 2): grouped by asset class, flat, or by a classification
/// scheme; a sort orders each group, or every holding when flat.
/// </summary>
public class HoldingsArrangementTests
{
    private static readonly WorkspaceLine Cash = Line("PMD", AssetClass.Cash, 300m, isCash: true);
    private static readonly WorkspaceLine Msft = Line("MSFT", AssetClass.Stocks, 400m);
    private static readonly WorkspaceLine Aapl = Line("AAPL", AssetClass.Stocks, 100m);
    private static readonly WorkspaceLine Spy = Line("SPY", AssetClass.Funds, 200m);

    private static readonly IReadOnlyList<WorkspaceGroup> Groups =
    [
        new(AssetClass.Cash, 300m, 0.3m, [Cash]),
        new(AssetClass.Stocks, 500m, 0.5m, [Msft, Aapl]),
        new(AssetClass.Funds, 200m, 0.2m, [Spy]),
    ];

    [Fact]
    public void ByAssetClassCashComesFirstAndTheSortOrdersEachGroup()
    {
        var sections = HoldingsArrangement.Arrange(Groups, HoldingsArrangement.ByAssetClass, TileSort.Ticker, descending: false);

        Assert.Equal(["Cash", "Stocks", "Funds"], sections.Select(section => section.Label));
        Assert.Equal(["AAPL", "MSFT"], sections[1].Lines.Select(line => line.Symbol));
        Assert.Equal((AssetClass?)AssetClass.Stocks, sections[1].Class);
        Assert.Equal((500m, 0.5m), (sections[1].Value, sections[1].Share));
    }

    [Fact]
    public void FlatEveryHoldingIsInOneOrderCashAmongThem()
    {
        var flat = Assert.Single(HoldingsArrangement.Arrange(Groups, HoldingsArrangement.Flat, TileSort.Value, descending: true));

        Assert.Equal(["MSFT", "PMD", "SPY", "AAPL"], flat.Lines.Select(line => line.Symbol));
        Assert.Equal((1000m, 1m), (flat.Value, flat.Share));
        Assert.Empty(HoldingsArrangement.Arrange([], HoldingsArrangement.Flat, TileSort.Value, descending: true));
    }

    [Fact]
    public void ByASchemeCashFirstThenLargestAndTheUnclassifiedLast()
    {
        var sic = new Dictionary<string, string> { ["MSFT"] = "7372 Prepackaged software", ["AAPL"] = "3571 Electronic computers" };

        var sections = HoldingsArrangement.Arrange(Groups, "sic", TileSort.Value, descending: true, classifications: sic);

        Assert.Equal(["Cash", "7372 Prepackaged software", "3571 Electronic computers", HoldingsArrangement.Unclassified], sections.Select(section => section.Label));
        Assert.Equal(0.2m, sections[^1].Share);
    }

    [Fact]
    public void APersonalIndexsStocksKeepTheRankingsOrderGroupedAndSortByTheDialsWeightFlat()
    {
        // In the ranking's order: AAPL before MSFT, though MSFT is held at more.
        IReadOnlyList<WorkspaceGroup> index = [new(AssetClass.Stocks, 500m, 1m, [Aapl with { Target = 0.6m }, Msft with { Target = 0.4m }])];
        decimal? Dial(WorkspaceLine line) => line.Target;

        var grouped = HoldingsArrangement.Arrange(index, HoldingsArrangement.ByAssetClass, TileSort.Weight, descending: true, Dial, AssetClass.Stocks);
        var flat = HoldingsArrangement.Arrange(index, HoldingsArrangement.Flat, TileSort.Weight, descending: false, Dial, AssetClass.Stocks);

        Assert.Equal(["AAPL", "MSFT"], grouped[0].Lines.Select(line => line.Symbol));
        Assert.Equal(["MSFT", "AAPL"], flat[0].Lines.Select(line => line.Symbol));
    }

    [Fact]
    public void ByRankARestrictedCompanyStaysInItsPlaceAndByValueItFallsLast()
    {
        // The ranking: NVDA, AAPL, MSFT.  AAPL is restricted and sold, so it is worth nothing.
        var nvda = Line("NVDA", AssetClass.Stocks, 500m);
        var sold = Aapl with { Quantity = 0m, Value = 0m, Weight = 0m, Restriction = new RestrictionView("ticker", "AAPL", Guid.Empty, "My portfolio", false) };
        IReadOnlyList<WorkspaceGroup> index = [new(AssetClass.Cash, 300m, 0.2m, [Cash]), new(AssetClass.Stocks, 900m, 0.6m, [nvda, Msft, sold]), new(AssetClass.Funds, 200m, 0.2m, [Spy])];
        int? Rank(WorkspaceLine line) => line.Symbol switch { "NVDA" => 1, "AAPL" => 2, "MSFT" => 3, _ => null };
        string[] Flat(TileSort sort, bool descending) =>
            [.. HoldingsArrangement.Arrange(index, HoldingsArrangement.Flat, sort, descending, line => line.Weight, AssetClass.Stocks, Rank)[0].Lines.Select(line => line.Symbol)];

        Assert.Equal(["PMD", "NVDA", "AAPL", "MSFT", "SPY"], Flat(TileSort.Rank, descending: false));
        Assert.Equal(["PMD", "MSFT", "AAPL", "NVDA", "SPY"], Flat(TileSort.Rank, descending: true));
        Assert.Equal("AAPL", Flat(TileSort.Value, descending: true)[^1]);

        // Grouped by asset class it keeps its place by value too.
        var grouped = HoldingsArrangement.Arrange(index, HoldingsArrangement.ByAssetClass, TileSort.Value, descending: true, line => line.Weight, AssetClass.Stocks, Rank);
        Assert.Equal(["NVDA", "AAPL", "MSFT"], grouped[1].Lines.Select(line => line.Symbol));
    }

    [Fact]
    public void OnlyGroupingsWithTheirClassificationsLoadedCanBeChosen()
    {
        Assert.True(HoldingsArrangement.IsChoosable(HoldingsArrangement.ByAssetClass));
        Assert.True(HoldingsArrangement.IsChoosable(HoldingsArrangement.Flat));
        Assert.False(HoldingsArrangement.IsChoosable("sic"));
        Assert.False(HoldingsArrangement.IsChoosable("nonsense"));
        Assert.Contains(HoldingsArrangement.Schemes, scheme => scheme.Source == "SIC · SEC EDGAR");
    }

    private static WorkspaceLine Line(string symbol, AssetClass assetClass, decimal value, bool isCash = false) =>
        new($"USD|{symbol}", symbol, symbol, assetClass, "USD", 1m, null, value, value / 1000m, null, isCash, false);
}
