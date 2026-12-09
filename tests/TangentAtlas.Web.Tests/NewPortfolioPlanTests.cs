// <copyright file="NewPortfolioPlanTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>A new portfolio's checks and the rows it writes: the plan alone, against a household as the Replica has it.</summary>
public class NewPortfolioPlanTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid Joe10 = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();
    private static readonly Guid PlayMoney = Guid.NewGuid();
    private static readonly Guid PlayAapl = Guid.NewGuid();
    private static readonly Guid Broker = Guid.NewGuid();
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly DateTimeOffset Sunday = new(2026, 11, 22, 16, 50, 0, TimeSpan.Zero);

    [Fact]
    public void ANewPortfolioIsJustThePortfolioManualAndEmptyAndAStar()
    {
        var keys = 0;
        var write = NewPortfolios.Build(Plan(), Context(), Sunday, () => new Guid(++keys, 0, 0, new byte[8]));
        var operations = write.Rows.Operations;

        // No model, no account, no money (founder, December 2): a Play Money account is added on its page and brings its
        // Play Money; how it is managed is chosen there.
        Assert.All(operations, operation => Assert.Equal("Insert", operation.Action));
        Assert.Equal(["Node", "Portfolio", "Edge", "Favorite"], operations.Select(operation => operation.Table));
        var portfolio = Row<PortfolioDto>(operations, "Portfolio");
        Assert.Equal((write.PortfolioId, (Guid?)null, "PMD"), (portfolio.PortfolioId, portfolio.ModelId, portfolio.BaseCurrency));
        Assert.Equal(("SPY Benchmark 2", "To compare with"), (Row<NodeDto>(operations, "Node").DisplayName, Row<NodeDto>(operations, "Node").Description));

        // Last in the household, from today (New York's); starred last.
        var edge = Row<EdgeDto>(operations, "Edge");
        Assert.Equal((write.PortfolioId, Household, 2, new DateOnly(2026, 11, 22)), (edge.ChildNodeId, edge.ParentNodeId, edge.Position, edge.Since));
        Assert.Equal((write.PortfolioId, 2), (Row<FavoriteDto>(operations, "Favorite").NodeId, Row<FavoriteDto>(operations, "Favorite").Position));
    }

    [Fact]
    public void ItsBaseCurrencyIsPlayMoneyOrDollars()
    {
        var dollars = NewPortfolios.Build(Plan() with { BaseCurrency = "USD" }, Context(), Sunday, Guid.NewGuid).Rows.Operations;

        Assert.Equal("USD", Row<PortfolioDto>(dollars, "Portfolio").BaseCurrency);
        Assert.Contains("Choose its base currency.", NewPortfolios.Problems(Plan() with { BaseCurrency = "XYZ" }, Context()));
    }

    [Fact]
    public void InAPortfolioUnstarred()
    {
        var operations = NewPortfolios.Build(Plan() with { Star = false, ParentId = Joe10 }, Context(), Sunday, Guid.NewGuid).Rows.Operations;

        Assert.Equal((Joe10, 3), (Rows<EdgeDto>(operations, "Edge")[0].ParentNodeId, Rows<EdgeDto>(operations, "Edge")[0].Position));
        Assert.Empty(Rows<FavoriteDto>(operations, "Favorite"));
    }

    [Theory]
    [InlineData("", "Give it a name.")]
    [InlineData("A very long portfolio name, over 32", "Keep the name to 32 characters.")]
    public void TheNameIsNeededAndShort(string name, string problem) =>
        Assert.Contains(problem, NewPortfolios.Problems(Plan() with { Name = name }, Context()));

    [Fact]
    public void ItGoesInTheHouseholdOrOneOfItsPortfolios() =>
        Assert.Contains("Choose where it goes.", NewPortfolios.Problems(Plan() with { ParentId = Guid.NewGuid() }, Context()));

    [Fact]
    public void APlanWithProblemsIsNotBuilt() =>
        Assert.Throws<ArgumentException>(() => NewPortfolios.Build(Plan() with { Name = string.Empty }, Context(), Sunday, Guid.NewGuid));

    private static NewPortfolioContext Context(Guid? broker = null) => new(
        Tenant,
        Household,
        [new PortfolioPlace(Household, "Top level", 0), new PortfolioPlace(Joe10, "Joe 10", 1)],
        new Dictionary<Guid, int> { [Household] = 2, [Joe10] = 3 },
        new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = (Aapl, AssetType.Equity), ["USD"] = (Dollar, AssetType.Cash) },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PAPER-100010", "PAPER-100020", "BOFA-CHK-4821" },
        broker ?? Broker,
        PlayMoney,
        Me,
        2,
        [new MeasuredVolatility(Joe10, "Joe 10", 0.1843m)],
        new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = PlayAapl });

    private static NewPortfolioPlan Plan() => new(Tenant, "SPY Benchmark 2", Household, true, "To compare with");

    private static T Row<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) => Rows<T>(operations, table).First();

    private static T[] Rows<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) =>
        [.. operations.Where(operation => operation.Table == table).Select(operation => operation.Row!.Value.Deserialize<T>(StandInLedger.Json)!)];
}
