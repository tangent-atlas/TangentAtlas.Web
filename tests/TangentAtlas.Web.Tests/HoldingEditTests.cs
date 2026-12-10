// <copyright file="HoldingEditTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>A Play Money account's holdings entered by hand: the ledger is asked for the quantities and cash the account should have.</summary>
public class HoldingEditTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Msft = Guid.NewGuid();
    private static readonly Guid Spy = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();

    [Fact]
    public void OnlyWhatChangesIsAskedForAsTheQuantityItShouldBe()
    {
        // AAPL up to 150, MSFT left out (removed), SPY (known) and QQQ (new) added, and $5,000 more cash.
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 150m), new HoldingTarget("spy", 10m), new HoldingTarget("QQQ", 20m, AssetType.Fund)], 15_000m);
        var write = HoldingEdits.Build(plan, Context(), Guid.NewGuid);

        Assert.Equal(["Node", "Asset", "Fund", "Symbol"], write.Rows.Operations.Select(operation => operation.Table));   // QQQ, new to the household
        Assert.Contains("\"currency\":\"PMD\"", write.Rows.Operations[3].Row!.Value.GetRawText(), StringComparison.Ordinal);   // listed in the account's currency
        var changes = write.Changes!;
        Assert.Equal([(Aapl, 150m), (Msft, 0m), (Spy, 10m)], changes.Holdings.Take(3).Select(holding => (holding.AssetId, holding.Quantity)));
        Assert.Equal(20m, changes.Holdings[3].Quantity);   // QQQ
        Assert.Equal(15_000m, changes.Cash);
    }

    [Fact]
    public void NothingChangedWritesNothing()
    {
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 100m), new HoldingTarget("MSFT", 50m)], 10_000m);
        var write = HoldingEdits.Build(plan, Context(), Guid.NewGuid);

        Assert.Empty(write.Rows.Operations);
        Assert.Null(write.Changes);
    }

    [Fact]
    public void AReadOnlyAccountsBalanceIsEnteredByHand()
    {
        var write = HoldingEdits.Build(new HoldingsEditPlan(Tenant, Account, [], -20_000m), Context(isReadOnly: true), Guid.NewGuid);

        Assert.Empty(write.Changes!.Holdings);
        Assert.Equal(-20_000m, write.Changes.Cash);
    }

    [Fact]
    public void OnlyPlayMoneyIsEditedAndQuantitiesMakeSense()
    {
        Assert.Contains(
            "Only a Play Money account's holdings are entered by hand: the others come from their institution.",
            HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [], 0m), Context(isPlayMoney: false)));
        Assert.Contains("This account holds only cash: its balance.", HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("SPY", 1m)], 0m), Context(isReadOnly: true)));

        var problems = HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", -1m), new HoldingTarget("aapl", 2m), new HoldingTarget("PMD", 5m), new HoldingTarget("MSFT", 0.0000001m)], -1m), Context());
        Assert.Contains("AAPL: shares from 0 to 1,000,000,000.", problems);
        Assert.Contains("AAPL is listed twice.", problems);
        Assert.Contains("PMD is cash: enter it as the account's cash.", problems);
        Assert.Contains("MSFT: shares to at most 6 decimal places.", problems);
        Assert.Contains("A brokerage account's cash can't be below zero.", problems);
    }

    private static HoldingsEditContext Context(bool isPlayMoney = true, bool isReadOnly = false) => new(
        Tenant,
        Account,
        isPlayMoney,
        isReadOnly,
        isReadOnly ? [] : [new EditableHolding(Aapl, "AAPL", AssetType.Equity, 100m, 342.10m), new EditableHolding(Msft, "MSFT", AssetType.Equity, 50m, 510m)],
        isReadOnly ? -18_500m : 10_000m,
        new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = (Aapl, AssetType.Equity), ["MSFT"] = (Msft, AssetType.Equity), ["SPY"] = (Spy, AssetType.Fund), ["PMD"] = (Dollar, AssetType.Cash) },
        Dollar,
        false,
        "PMD",
        new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = Aapl, ["MSFT"] = Msft, ["SPY"] = Spy });
}
