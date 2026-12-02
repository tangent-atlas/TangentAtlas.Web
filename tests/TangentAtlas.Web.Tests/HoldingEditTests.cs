// <copyright file="HoldingEditTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>A Play Money account's holdings entered by hand: transfers of securities in and out, and cash moved.</summary>
public class HoldingEditTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Msft = Guid.NewGuid();
    private static readonly Guid Spy = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();
    private static readonly DateTimeOffset Tuesday = new(2026, 11, 24, 21, 30, 0, TimeSpan.Zero);

    [Fact]
    public void SharesComeInAndGoOutAsTransfersAndCashAsADeposit()
    {
        // AAPL up to 150, MSFT left out (removed), SPY (known) and QQQ (new) added, and $5,000 more cash.
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 150m), new HoldingTarget("spy", 10m), new HoldingTarget("QQQ", 20m, AssetType.Fund)], 15_000m);
        var write = HoldingEdits.Build(plan, Context(), Tuesday, Guid.NewGuid);

        Assert.Equal(["Node", "Asset", "Fund", "Symbol"], write.Rows.Operations.Select(operation => operation.Table));   // QQQ, new to the household
        Assert.Contains("\"currency\":\"PMD\"", write.Rows.Operations[3].Row!.Value.GetRawText(), StringComparison.Ordinal);   // listed in the account's currency
        var events = write.Changes!.Events;
        Assert.Equal([EventType.ReceiveAndDeliver, EventType.ReceiveAndDeliver, EventType.CashMovement], events.Select(message => message.EventType));
        Assert.All(events, message => Assert.Equal(EventSource.Simulator, message.Source));

        var incoming = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(events[0]);
        Assert.Equal(DeliveryReason.TransferIn, incoming.Reason);
        Assert.Equal([(Aapl, 50m, (decimal?)17_105m), (Spy, 10m, null)], incoming.Items.Take(2).Select(item => (item.AssetId, item.Quantity, item.Amount)));
        Assert.Equal(20m, incoming.Items[2].Quantity);   // QQQ, at no known price yet

        var outgoing = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(events[1]);
        Assert.Equal((DeliveryReason.TransferOut, Msft, -50m, (decimal?)-25_500m), (outgoing.Reason, outgoing.Items[0].AssetId, outgoing.Items[0].Quantity, outgoing.Items[0].Amount));

        var cash = NewAccountPlanTests.Payload<CashMovementEvent>(events[2]);
        Assert.Equal((Dollar, 5_000m, CashMethod.Ach), (cash.Items[0].AssetId, cash.Items[0].Quantity, cash.Method));
    }

    [Fact]
    public void NothingChangedWritesNothing()
    {
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 100m), new HoldingTarget("MSFT", 50m)], 10_000m);
        var write = HoldingEdits.Build(plan, Context(), Tuesday, Guid.NewGuid);

        Assert.Empty(write.Rows.Operations);
        Assert.Null(write.Changes);
    }

    [Fact]
    public void AReadOnlyAccountsBalanceIsEnteredByHand()
    {
        var write = HoldingEdits.Build(new HoldingsEditPlan(Tenant, Account, [], -20_000m), Context(isReadOnly: true), Tuesday, Guid.NewGuid);

        var cash = NewAccountPlanTests.Payload<CashMovementEvent>(Assert.Single(write.Changes!.Events));
        Assert.Equal((-1_500m, CashMethod.Other), (cash.Items[0].Quantity, cash.Method));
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
