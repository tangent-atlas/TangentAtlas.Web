// <copyright file="PrimaryAccountTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// The primary broker (founder, December 2): the brokerage account a portfolio's model trades through, set on its Settings
/// page.  With one brokerage account it is that one; with several, the person chooses; the model trades in its currency.
/// </summary>
public class PrimaryAccountTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid Second = Guid.Parse("4a6f6531-3020-7061-7065-7200000000d1");

    [Fact]
    public async Task OneBrokerIsThePrimaryAndWithASecondThePersonChooses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // One brokerage account (the Play Money one): it is the primary broker without being named, and the model trades
        // in Play Money.  The choice is shown, with nothing to choose.
        var joe10 = LedgerProjection.FindPortfolio(lease!.View, Joe10)!;
        var only = Assert.Single(joe10.PrimaryChoices ?? []);
        Assert.Equal(only.AccountId, joe10.PrimaryBroker?.AccountId);
        Assert.Equal(Currencies.PlayMoney, joe10.TradingCurrency);
        var settings = await client.GetStringAsync($"/portfolios/{Joe10}/settings", cancellationToken);
        Assert.Contains("Primary broker", settings, StringComparison.Ordinal);
        Assert.Contains("Its model trades through its brokerage account.", settings, StringComparison.Ordinal);

        // A second brokerage account in the Joe 10.
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        factory.Ledger.Publish(tenantId, new LedgerSyncChanges
        {
            Node = new() { Rows = [new NodeDto { NodeId = Second, DisplayName = "Second", FullName = "Second", NodeType = NodeType.Account }] },
            Account = new() { Rows = [new AccountDto { AccountId = Second, AccountType = AccountType.Brokerage, ExternalAccountId = "PAPER-100040", InstitutionId = Guid.Parse(StandInLedger.Broker) }] },
            Edge = new() { Rows = [new EdgeDto { ChildNodeId = Second, ParentNodeId = Joe10, Position = 1, Since = new DateOnly(2026, 10, 15) }] },
            Position = new() { Rows = [StandInLedger.Holding(Second, Guid.Parse("c392f7e0-339b-83d7-b1ff-bf8b60012fb7"), AssetType.Cash, 10_000m)] },
        });
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (LedgerProjection.FindPortfolio(lease.View, Joe10)?.PrimaryChoices is not { Count: 2 })
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The second account didn't arrive.");
            await Task.Delay(50, cancellationToken);
        }

        // Two and none named: no primary broker until the person chooses.
        Assert.Null(LedgerProjection.FindPortfolio(lease.View, Joe10)!.PrimaryBroker);
        Assert.Contains("Choose one", await client.GetStringAsync($"/portfolios/{Joe10}/settings", cancellationToken), StringComparison.Ordinal);

        await lease.SetPrimaryAccountAsync(Joe10, Second, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (_, body) = factory.Ledger.Writes[^1];
            Assert.Contains($"\"primaryAccountId\":\"{Second}\"", body, StringComparison.Ordinal);
        }

        Assert.Equal(Second, LedgerProjection.FindPortfolio(lease.View, Joe10)!.PrimaryBroker?.AccountId);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetPrimaryAccountAsync(Joe10, Guid.NewGuid(), cancellationToken));
    }

    [Fact]
    public void AddingASecondBrokerNamesTheFirstThePrimary()
    {
        var first = Account(isPlayMoney: true);
        var one = Portfolio([first]);

        // The first brokerage account: nothing to name (it is the only one).  A second: the first is named, so the model
        // keeps trading through it.  Not for a bank account, and not when it is already named.
        Assert.Null(NewAccounts.PrimaryToKeep(NewAccountKind.Brokerage, Portfolio([])));
        Assert.Equal(first.AccountId, NewAccounts.PrimaryToKeep(NewAccountKind.Brokerage, one));
        Assert.Null(NewAccounts.PrimaryToKeep(NewAccountKind.Checking, one));
        Assert.Null(NewAccounts.PrimaryToKeep(NewAccountKind.Brokerage, one with { PrimaryAccountId = first.AccountId }));

        // Several and none named: the person chooses.
        Assert.Null(NewAccounts.PrimaryToKeep(NewAccountKind.Brokerage, Portfolio([first, Account(isPlayMoney: false)])));
    }

    [Fact]
    public void TheModelTradesInThePrimaryBrokersCurrencyNotTheBaseCurrency()
    {
        var play = Account(isPlayMoney: true);
        var schwab = Account(isPlayMoney: false);

        // Shown in Play Money, trading through Schwab: it trades dollars; and the reverse.  No broker: its base currency.
        Assert.Equal(Currencies.Dollar, (Portfolio([play, schwab]) with { PrimaryAccountId = schwab.AccountId, BaseCurrency = Currencies.PlayMoney }).TradingCurrency);
        Assert.Equal(Currencies.PlayMoney, (Portfolio([play, schwab]) with { PrimaryAccountId = play.AccountId, BaseCurrency = Currencies.Dollar }).TradingCurrency);
        Assert.Equal(Currencies.PlayMoney, (Portfolio([]) with { BaseCurrency = Currencies.PlayMoney }).TradingCurrency);

        // A primary that is no longer one of its accounts: none, until the person chooses again.
        Assert.Null((Portfolio([play, schwab]) with { PrimaryAccountId = Guid.NewGuid() }).PrimaryBroker);
    }

    [Fact]
    public void OnlyWhatItsBrokersOfferCanBeAdded()
    {
        var play = Account(isPlayMoney: true);
        var schwab = Account(isPlayMoney: false);
        SecurityChoice paper = new("NVDA", "NVIDIA", AssetClass.Stocks, Currencies.PlayMoney);
        SecurityChoice dollars = new("USD", "US Dollar", AssetClass.Cash, Currencies.Dollar);

        // No brokerage account: nothing, whatever its base currency.  Play Money: Play Money's only, its currency included.
        Assert.Empty((Portfolio([]) with { BaseCurrency = Currencies.PlayMoney }).BrokerCurrencies);
        Assert.NotNull(Portfolio([]).OfferProblem([paper]));
        Assert.Equal([Currencies.PlayMoney], Portfolio([play]).BrokerCurrencies);
        Assert.Null(Portfolio([play]).OfferProblem([paper]));
        Assert.Contains("USD", Portfolio([play]).OfferProblem([paper, dollars]), StringComparison.Ordinal);

        // Several brokers: what any of them offers, the trading one's first.
        var both = Portfolio([play, schwab, Account(isPlayMoney: true)]) with { PrimaryAccountId = schwab.AccountId };
        Assert.Equal([Currencies.Dollar, Currencies.PlayMoney], both.BrokerCurrencies);
        Assert.Null(both.OfferProblem([paper, dollars]));
    }

    private static AccountView Account(bool isPlayMoney) =>
        new(Guid.NewGuid(), isPlayMoney ? "Play Money" : "Schwab", "Brokerage", isPlayMoney ? "Play Money Brokerage" : "Charles Schwab", null, 0m, 0m, 0m, null, null, [], null, [], IsPlayMoney: isPlayMoney, IsTradable: true);

    private static PortfolioView Portfolio(IReadOnlyList<AccountView> brokers) =>
        new(Guid.NewGuid(), "Joe 10", 0m, [], null, 0m, [], brokers, false, [], null, false, [], PrimaryChoices: brokers);
}
