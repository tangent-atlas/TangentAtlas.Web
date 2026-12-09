// <copyright file="ModelLinesAndChartsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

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

    private static readonly IReadOnlyDictionary<string, Guid> Listings = new Dictionary<string, Guid>
    {
        ["USD|AAPL"] = Aapl,
        ["USD|MSFT"] = Msft,
        ["USD|NVDA"] = Nvda,
    };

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
    public void AWeightTypedIsTheLinesFraction()
    {
        // Typed for a line in the model, for one added, for one re-added, and for a holding the model doesn't name yet
        // (December 2: target weights seek the weights given in the model).
        var weights = new Dictionary<string, decimal> { ["USD|MSFT"] = 0.40m, ["USD|NVDA"] = 0.15m, ["USD|AAPL"] = 0.05m };
        var rows = ModelChanges.Build(Joe10(), [new SecurityChoice("AAPL", "Apple", AssetClass.Stocks, "USD")], [], Listings, Guid.NewGuid, weights);

        Assert.Equal(
            [("Update", Aapl, (decimal?)0.05m), ("Update", Msft, 0.40m), ("Insert", Nvda, 0.15m)],
            rows.Select(row => (row.Action, WeightOf(row).AssetId, WeightOf(row).Fraction)));

        // The model's own weight typed back changes nothing; a removed line's weight is its zero.
        Assert.Empty(ModelChanges.Build(Joe10(), [], [], Listings, Guid.NewGuid, new Dictionary<string, decimal> { ["USD|MSFT"] = 0.54m }));
        var gone = ModelChanges.Build(Joe10(), [], ["USD|MSFT"], Listings, Guid.NewGuid, new Dictionary<string, decimal> { ["USD|MSFT"] = 0.30m }).Single();
        Assert.Equal((Msft, (decimal?)0m), (WeightOf(gone).AssetId, WeightOf(gone).Fraction));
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

    private static ModelView Joe10(ModelKind kind = ModelKind.FixedWeights, bool inherited = false) =>
        new(
            "Joe 10",
            kind,
            CashRule.None,
            null,
            null,
            [
                new ModelLineView("MSFT", "USD", AssetClass.Stocks, 0.54m, Msft, 7),
                new ModelLineView("AAPL", "USD", AssetClass.Stocks, 0m, Aapl, 8),
            ],
            inherited,
            ModelId);

    private static WeightDto WeightOf(LedgerScriptOperation operation) => operation.Row!.Value.Deserialize<WeightDto>(Json)!;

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
