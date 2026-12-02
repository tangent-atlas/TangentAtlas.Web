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
    public void ABenchmarkOfSpyUnderAVolatilityTargetIsAModelAPortfolioAnAccountAndAStar()
    {
        var keys = 0;
        var write = NewPortfolios.Build(Benchmark(), Context(), Sunday, () => new Guid(++keys, 0, 0, new byte[8]));
        var operations = write.Rows.Operations;

        Assert.All(operations, operation => Assert.Equal("Insert", operation.Action));
        Assert.Equal(
            ["Model", "Node", "Asset", "Fund", "Symbol", "Weight", "Node", "Portfolio", "Edge", "Node", "Account", "Brokerage", "Symbol", "Edge", "Favorite"],
            operations.Select(operation => operation.Table));

        var model = Row<ModelDto>(operations, "Model");
        Assert.Equal((ModelKind.FixedWeights, CashRule.VolatilityTarget, (decimal?)0.18m, (int?)21, 0.005m), (model.ModelKind, model.CashRule, model.VolatilityTarget, model.VolatilityWindow, model.Band));
        Assert.Equal("SPY Benchmark 2: SPY at 18% volatility", model.Name);

        // SPY is new to the household: a fund, listed in Play Money (PMD|SPY, quoted at the market's price), which the weight
        // names (model-rules.md: a weight names a security).  Its weight is the whole mix; the thermostat sets the cash.
        var symbol = Row<SymbolDto>(operations, "Symbol");
        Assert.Equal((SymbolScheme.Ticker, "SPY", "PMD"), (symbol.Scheme, symbol.Code, symbol.Currency));
        Assert.Equal(["PMD"], Rows<AssetDto>(operations, "Asset").Select(asset => asset.QuoteCurrency));
        Assert.Equal((1m, symbol.NodeId), (Row<WeightDto>(operations, "Weight").Fraction, Row<WeightDto>(operations, "Weight").AssetId));

        // The portfolio goes last in the household, from today (New York's), with its model.
        var edges = Rows<EdgeDto>(operations, "Edge");
        Assert.Equal((Household, 2, new DateOnly(2026, 11, 22)), (edges[0].ParentNodeId, edges[0].Position, edges[0].Since));
        Assert.Equal((write.PortfolioId, write.AccountId), (edges[0].ChildNodeId, edges[1].ChildNodeId));
        Assert.Equal((model.ModelId, "PMD"), (Row<PortfolioDto>(operations, "Portfolio").ModelId, Row<PortfolioDto>(operations, "Portfolio").BaseCurrency));

        // Its Play Money account, at the household's Play Money broker, numbered after the others.
        var account = Row<AccountDto>(operations, "Account");
        Assert.Equal((AccountType.Brokerage, Broker, "PAPER-100030", false), (account.AccountType, account.InstitutionId, account.ExternalAccountId, account.IsReadOnly));
        Assert.Equal(new FavoriteDto { UserId = Me, NodeId = write.PortfolioId, Position = 2 }.NodeId, Row<FavoriteDto>(operations, "Favorite").NodeId);
        Assert.Equal(2, Row<FavoriteDto>(operations, "Favorite").Position);

        // The deposit: Play Money, the household's PMD cash, into the new account.
        var deposit = Assert.Single(write.Deposit.Events);
        Assert.Equal((EventType.CashMovement, EventSource.Simulator), (deposit.EventType, deposit.Source));
        var cash = NewAccountPlanTests.Payload<CashMovementEvent>(deposit);
        Assert.Equal((write.AccountId, PlayMoney, 1_000_000m), (cash.AccountId, Assert.Single(cash.Items).AssetId, cash.Items[0].Quantity));
    }

    [Fact]
    public void AKnownTickerIsReusedAndFullyInvestedHasNoTarget()
    {
        var plan = Benchmark(new NewHolding("AAPL", 60m), new NewHolding("QQQ", 40m, AssetType.Fund)) with { VolatilityTarget = null, Star = false, ParentId = Joe10 };
        var write = NewPortfolios.Build(plan, Context(), Sunday, Guid.NewGuid);
        var operations = write.Rows.Operations;

        var model = Row<ModelDto>(operations, "Model");
        Assert.Equal((CashRule.None, (decimal?)null), (model.CashRule, model.VolatilityTarget));
        Assert.Equal("SPY Benchmark 2: AAPL 60%, QQQ 40%, fully invested", model.Name);
        var weights = Rows<WeightDto>(operations, "Weight");
        Assert.Equal((PlayAapl, 0.6m), (weights[0].AssetId, weights[0].Fraction));   // the household's PMD|AAPL
        Assert.Equal(0.4m, weights[1].Fraction);
        Assert.Equal(["PMD"], Rows<AssetDto>(operations, "Asset").Select(asset => asset.QuoteCurrency));   // PMD|QQQ only: PMD|AAPL is already listed
        Assert.Equal((Joe10, 3), (Rows<EdgeDto>(operations, "Edge")[0].ParentNodeId, Rows<EdgeDto>(operations, "Edge")[0].Position));
        Assert.Empty(Rows<FavoriteDto>(operations, "Favorite"));
    }

    [Fact]
    public void AHouseholdWithoutAPlayMoneyBrokerGetsOne()
    {
        var context = Context() with { PlayMoneyBrokerId = null };
        var operations = NewPortfolios.Build(Benchmark(), context, Sunday, Guid.NewGuid).Rows.Operations;

        var broker = Row<InstitutionDto>(operations, "Institution");
        Assert.Equal((NewPortfolios.PlayMoneyBroker, EventSource.Simulator), (broker.Name, broker.Source));
        Assert.Equal(broker.InstitutionId, Row<AccountDto>(operations, "Account").InstitutionId);
    }

    [Fact]
    public void AHouseholdWithoutPlayMoneyGetsIt()
    {
        var write = NewPortfolios.Build(Benchmark(), Context() with { PlayMoneyId = null }, Sunday, Guid.NewGuid);
        var cash = Row<CashDto>(write.Rows.Operations, "Cash");
        Assert.Equal((CashType.Currency, "PMD"), (cash.CashType, cash.CurrencyCode));
        Assert.Contains(Rows<SymbolDto>(write.Rows.Operations, "Symbol"), symbol => (symbol.Scheme, symbol.Code, symbol.Currency, symbol.NodeId) == (SymbolScheme.Currency, "PMD", "PMD", cash.AssetId));
        Assert.Equal(cash.AssetId, NewAccountPlanTests.Payload<CashMovementEvent>(write.Deposit.Events[0]).Items[0].AssetId);
    }

    [Theory]
    [InlineData("", "Give it a name.")]
    [InlineData("A very long portfolio name, over 32", "Keep the name to 32 characters.")]
    public void TheNameIsNeededAndShort(string name, string problem) =>
        Assert.Contains(problem, NewPortfolios.Problems(Benchmark() with { Name = name }, Context()));

    [Fact]
    public void ThePercentsAddUpToAHundredAndEachTickerOnce()
    {
        var problems = NewPortfolios.Problems(Benchmark(new NewHolding("SPY", 50m), new NewHolding("spy", 40m), new NewHolding("not a ticker", 0m), new NewHolding("USD", 10m)), Context());

        Assert.DoesNotContain(problems, problem => problem.StartsWith("The percents", StringComparison.Ordinal));   // 50 + 40 + 0 + 10
        Assert.Contains("SPY is listed twice.", problems);
        Assert.Contains("NOT A TICKER isn't a ticker (letters, digits, a dot or a dash, up to ten).", problems);
        Assert.Contains("NOT A TICKER needs a percent above zero.", problems);
        Assert.Contains("USD is cash: the cash comes from how much is invested.", problems);
        Assert.Contains("The percents add up to 90%; they must add up to 100%.", NewPortfolios.Problems(Benchmark(new NewHolding("SPY", 90m)), Context()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.01)]
    public void TheVolatilityTargetIsAboveZeroAndAtMostOne(double target) =>
        Assert.Contains("The volatility target is from 0.01 to 1.00.", NewPortfolios.Problems(Benchmark() with { VolatilityTarget = (decimal)target }, Context()));

    [Fact]
    public void APlanWithProblemsIsNotBuilt() =>
        Assert.Throws<ArgumentException>(() => NewPortfolios.Build(Benchmark() with { Name = string.Empty }, Context(), Sunday, Guid.NewGuid));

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

    private static NewPortfolioPlan Benchmark(params NewHolding[] holdings) =>
        new(Tenant, "SPY Benchmark 2", Household, holdings.Length == 0 ? [new NewHolding("spy", 100m, AssetType.Fund)] : holdings, 0.18m, 1_000_000m, true);

    private static T Row<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) => Rows<T>(operations, table).First();

    private static T[] Rows<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) =>
        [.. operations.Where(operation => operation.Table == table).Select(operation => operation.Row!.Value.Deserialize<T>(StandInLedger.Json)!)];
}
