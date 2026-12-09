// <copyright file="NewAccountPlanTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>A new Play Money account's checks and the rows and balance it writes, against a household as the Replica has it.</summary>
public class NewAccountPlanTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid Joe10 = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();
    private static readonly Guid Broker = Guid.NewGuid();
    private static readonly DateTimeOffset Tuesday = new(2026, 11, 24, 21, 30, 0, TimeSpan.Zero);

    [Fact]
    public void ACheckingAccountIsReadOnlyLastInItsPortfolioWithItsBalanceEnteredByHand()
    {
        var write = NewAccounts.Build(Plan(NewAccountKind.Checking, 25_000m), Context(), Tuesday, Guid.NewGuid);
        var operations = write.Rows.Operations;

        Assert.Equal(["Node", "Account", "Symbol", "Edge"], operations.Select(operation => operation.Table));
        var node = Row<NodeDto>(operations, "Node");
        Assert.Equal(("Checking", "Kept for the house fund", NodeType.Account), (node.DisplayName, node.Description, node.NodeType));
        var account = Row<AccountDto>(operations, "Account");
        Assert.Equal((AccountType.Deposit, true, Broker, "PAPER-100030"), (account.AccountType, account.IsReadOnly, account.InstitutionId, account.ExternalAccountId));
        var edge = Row<EdgeDto>(operations, "Edge");
        Assert.Equal((Joe10, 3, new DateOnly(2026, 11, 24)), (edge.ParentNodeId, edge.Position, edge.Since));

        var balance = Payload<CashMovementEvent>(Assert.Single(write.Balance!.Events));
        Assert.Equal((CashMethod.Other, 25_000m, Dollar), (balance.Method, Assert.Single(balance.Items).Quantity, balance.Items[0].AssetId));
    }

    [Fact]
    public void AFirstPlayMoneyAccountBringsTheBrokerSettlingInPlayMoneyUnderItsFixedId()
    {
        // A household with no Play Money broker and no Play Money yet: its cash first (fixed ID), then the broker settling in it.
        var context = Context() with { PlayMoneyBrokerId = null, PlayMoneyId = null };
        var write = NewAccounts.Build(Plan(NewAccountKind.Brokerage, 1_000m), context, Tuesday, Guid.NewGuid);
        var operations = write.Rows.Operations;

        Assert.Equal(["Node", "Asset", "Cash", "Symbol", "Institution"], operations.Take(5).Select(operation => operation.Table));
        Assert.Equal(CurrencyAssets.PlayMoneyId, Row<NodeDto>(operations, "Node").NodeId);
        Assert.Equal(CurrencyAssets.PlayMoneyId, Row<InstitutionDto>(operations, "Institution").SettlementAssetId);
        Assert.Equal(CurrencyAssets.PlayMoneyId, Payload<CashMovementEvent>(write.Balance!.Events[0]).Items[0].AssetId);
        Assert.Single(operations, operation => operation.Table == "Cash");   // its cash, once
    }

    [Theory]
    [InlineData(NewAccountKind.CreditCard, AccountType.CreditCard)]
    [InlineData(NewAccountKind.Loan, AccountType.Loan)]
    public void WhatACardOrALoanOwesIsEnteredBelowZero(NewAccountKind kind, AccountType type)
    {
        var write = NewAccounts.Build(Plan(kind, 18_500m), Context(), Tuesday, Guid.NewGuid);

        Assert.Equal((type, true), (Row<AccountDto>(write.Rows.Operations, "Account").AccountType, Row<AccountDto>(write.Rows.Operations, "Account").IsReadOnly));
        Assert.Equal(-18_500m, Payload<CashMovementEvent>(write.Balance!.Events[0]).Items[0].Amount);
    }

    [Fact]
    public void ABrokerageAccountTradesAndStartsEmptyWithoutADeposit()
    {
        var write = NewAccounts.Build(Plan(NewAccountKind.Brokerage, 0m), Context(), Tuesday, Guid.NewGuid);

        Assert.Equal(["Node", "Account", "Brokerage", "Symbol", "Edge"], write.Rows.Operations.Select(operation => operation.Table));
        Assert.False(Row<AccountDto>(write.Rows.Operations, "Account").IsReadOnly);
        Assert.Null(write.Balance);
    }

    [Fact]
    public void AnAccountGoesInAPortfolioOrAtTheTopLevelWithANameOf32CharactersAndADescriptionOf255()
    {
        var problems = NewAccounts.Problems(Plan(NewAccountKind.Savings, -1m) with { PortfolioId = Guid.NewGuid(), Name = new string('n', 33), Description = new string('d', 256) }, Context());

        Assert.Contains("Choose the portfolio it goes in.", problems);
        Assert.Contains("Keep the name to 32 characters.", problems);
        Assert.Contains("Keep the description to 255 characters.", problems);
        Assert.Contains("Balance: from 0 to $100,000,000.", problems);
        Assert.Empty(NewAccounts.Problems(Plan(NewAccountKind.Savings, 1m) with { Name = new string('n', 32), Description = new string('d', 255) }, Context()));
        Assert.Empty(NewAccounts.Problems(Plan(NewAccountKind.Brokerage, 1m) with { PortfolioId = Household }, Context()));   // the top level (founder, November 27)
    }

    internal static T Payload<T>(EventMessage message) => message.Payload.Deserialize<T>(StandInLedger.Json)!;

    private static NewPortfolioContext Context() => new(
        Tenant,
        Household,
        [new PortfolioPlace(Household, "Top level", 0), new PortfolioPlace(Joe10, "Joe 10", 1)],
        new Dictionary<Guid, int> { [Household] = 2, [Joe10] = 3 },
        new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase) { ["USD"] = (Dollar, AssetType.Cash) },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PAPER-100010", "PAPER-100020" },
        Broker,
        Dollar,
        Guid.NewGuid(),
        2,
        []);

    private static NewAccountPlan Plan(NewAccountKind kind, decimal amount) =>
        new(Tenant, Joe10, kind, NewAccounts.Label(kind), "Kept for the house fund", amount);

    private static T Row<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) =>
        operations.Where(operation => operation.Table == table).Select(operation => operation.Row!.Value.Deserialize<T>(StandInLedger.Json)!).First();
}
