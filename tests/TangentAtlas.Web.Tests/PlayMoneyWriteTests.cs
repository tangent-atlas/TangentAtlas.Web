// <copyright file="PlayMoneyWriteTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TangentAtlas.Web.Ledger;

/// <summary>Accounts and holdings written as the person, through their live ledger, and the pages that offer them.</summary>
public class PlayMoneyWriteTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task ACheckingAccountIsAddedToAPortfolioAsThePerson()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContextOf(Joe10);
        Assert.NotNull(context);

        var accountId = await lease.CreateAccountAsync(new NewAccountPlan(context!.TenantId, Joe10, NewAccountKind.Checking, "Everyday checking", "Bills and groceries", 4_200m), cancellationToken);

        var portfolio = LedgerProjection.FindPortfolio(lease.View, Joe10)!;
        var account = Assert.Single(portfolio.Accounts, account => account.AccountId == accountId);
        Assert.Equal(("Everyday checking", "Bills and groceries", "Deposit", true, 4_200m), (account.Name, account.Description, account.Type, account.IsPlayMoney, account.In("PMD").NetContributions));   // Play Money: nothing in the Joe 10's dollars
    }

    [Fact]
    public async Task ABrokerageAccountIsOpenedAtTheBrokerageEmptyThenGivenItsCash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContextOf(Joe10)!;

        var accountId = await lease.CreateAccountAsync(new NewAccountPlan(context.TenantId, Joe10, NewAccountKind.Brokerage, "Play brokerage", null, 250_000m), cancellationToken);

        string[] paths;
        lock (factory.Ledger.Writes)
        {
            paths = [.. factory.Ledger.Writes.Select(write => write.Path).Where(path => path.Contains($"/accounts/{accountId}/", StringComparison.Ordinal))];
        }

        Assert.Equal([$"/v1/tenants/{context.TenantId}/accounts/{accountId}/open", $"/v1/tenants/{context.TenantId}/accounts/{accountId}/holdings"], paths);   // no opening balance
        var account = Assert.Single(LedgerProjection.FindPortfolio(lease.View, Joe10)!.Accounts, account => account.AccountId == accountId);
        Assert.Equal(250_000m, account.In("PMD").NetContributions);
    }

    [Fact]
    public async Task AnOpeningBalanceItsBrokerDidntTakeIsSentAgainWithoutASecondAccount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContextOf(Joe10)!;
        factory.Ledger.IsBrokerDown = true;
        var logged = factory.Logs.Entries.Count;
        OpeningBalanceException refused;
        try
        {
            refused = await Assert.ThrowsAsync<OpeningBalanceException>(() => lease.CreateAccountAsync(new NewAccountPlan(context.TenantId, Joe10, NewAccountKind.Savings, "Rainy day", null, 500m), cancellationToken));
        }
        finally
        {
            factory.Ledger.IsBrokerDown = false;
        }

        Assert.Contains("the broker isn't answering", refused.Message, StringComparison.Ordinal);
        Assert.Contains(factory.Logs.Since(logged), entry => entry.Level == LogLevel.Warning && entry.Message.StartsWith("The ledger answered 503 to POST ", StringComparison.Ordinal) && entry.Message.Contains("/opening-balance", StringComparison.Ordinal));
        var accountId = await lease.OpenBalanceAsync(context.TenantId, refused.Write, cancellationToken);
        var account = Assert.Single(LedgerProjection.FindPortfolio(lease.View, Joe10)!.Accounts, account => account.Name == "Rainy day");
        Assert.Equal((accountId, 500m), (account.AccountId, account.In("PMD").NetContributions));
    }

    [Fact]
    public async Task ADescriptionIsShownUnderAPortfoliosName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContexts().Single();

        var plan = new NewPortfolioPlan(context.TenantId, "A benchmark with a longer name", context.HouseholdId, true, "SPY at the Joe 10's risk");
        var portfolioId = await lease.CreatePortfolioAsync(plan, cancellationToken);

        Assert.Equal(("A benchmark with a longer name", "SPY at the Joe 10's risk"), (LedgerProjection.FindPortfolio(lease.View, portfolioId)!.Name, LedgerProjection.FindPortfolio(lease.View, portfolioId)!.Description));
    }

    [Fact]
    public async Task ThePortfolioPagesPlusAddsAPortfolioOrAnAccount()
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync($"/portfolios/{Joe10}", TestContext.Current.CancellationToken);
        Assert.Contains($"href=\"portfolios/new?parent={Joe10}\"", page, StringComparison.Ordinal);
        Assert.Contains($"href=\"accounts/new?portfolio={Joe10}\"", page, StringComparison.Ordinal);

        // Three steps, each its own address (December 2): the kind, then the broker's tile, then the name, description and
        // opening balance.
        var kinds = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/new?portfolio={Joe10}", TestContext.Current.CancellationToken));
        Assert.Contains("New account in Joe 10", kinds, StringComparison.Ordinal);
        Assert.Contains($"href=\"accounts/new?portfolio={Joe10}&kind=credit-card\"", kinds, StringComparison.Ordinal);
        Assert.DoesNotContain("Add account", kinds, StringComparison.Ordinal);

        var brokers = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/new?portfolio={Joe10}&kind=brokerage", TestContext.Current.CancellationToken));
        Assert.Contains($"href=\"accounts/new?portfolio={Joe10}&kind=brokerage&at=play-money\"", brokers, StringComparison.Ordinal);
        Assert.Contains("Interactive Brokers", brokers, StringComparison.Ordinal);

        var details = await client.GetStringAsync($"/accounts/new?portfolio={Joe10}&kind=brokerage&at=play-money", TestContext.Current.CancellationToken);
        Assert.Matches(@"<span>Name</span>[\s\S]*<span>Description[\s\S]*<span>Opening balance</span>", details);   // name and description first
        Assert.Contains("Add account", details, StringComparison.Ordinal);
        Assert.Contains("A brokerage account at Play Money Brokerage.", details, StringComparison.Ordinal);
        Assert.Matches(@"type=""number""[^>]*value=""1000000""", details);   // the million its tile offers
    }

    [Fact]
    public async Task APlayMoneyAccountOffersToEditItsHoldings()
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken);

        Assert.Contains("Edit holdings", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HoldingsEditedByHandAreSentAsWhatTheAccountShouldHold()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account);
        Assert.NotNull(context);
        Assert.Equal((true, false, true), (context!.IsPlayMoney, context.IsReadOnly, context.IsGoverned));
        Assert.Equal(["AAPL", "MSFT"], context.Holdings.Select(holding => holding.Symbol));

        int before;
        lock (factory.Ledger.Writes)
        {
            before = factory.Ledger.Writes.Count;
        }

        await lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [new HoldingTarget("AAPL", 1_000m), new HoldingTarget("MSFT", 1_100m)], context.Cash), cancellationToken);

        lock (factory.Ledger.Writes)
        {
            var (path, body) = Assert.Single(factory.Ledger.Writes.Skip(before));
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/accounts/{StandInLedger.Account}/holdings", path);
            var change = JsonSerializer.Deserialize<HoldingsChangeRequest>(body, StandInLedger.Json)!;
            Assert.Equal(new HoldingQuantity(Guid.Parse(StandInLedger.Aapl), 1_000m), Assert.Single(change.Holdings));
            Assert.Null(change.Cash);
        }
    }

    [Fact]
    public async Task ATickerTheBrokerDoesntOfferIsRefusedBeforeAnythingIsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account)!;
        int before;
        lock (factory.Ledger.Writes)
        {
            before = factory.Ledger.Writes.Count;
        }

        var held = context.Holdings.Select(holding => new HoldingTarget(holding.Symbol, holding.Quantity, holding.Kind));
        var refused = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [.. held, new HoldingTarget("ZZZZ", 1m)], context.Cash), cancellationToken));

        Assert.Equal("ZZZZ: Not Found.", refused.Message);
        lock (factory.Ledger.Writes)
        {
            Assert.Equal(before, factory.Ledger.Writes.Count);   // no listing left behind for it
        }
    }

    [Fact]
    public async Task NoTickerIsAddedWhileTheBrokersListCantBeRead()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account)!;
        var held = context.Holdings.Select(holding => new HoldingTarget(holding.Symbol, holding.Quantity, holding.Kind));
        factory.Ledger.IsListUnread = true;
        try
        {
            var refused = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [.. held, new HoldingTarget("SPY", 1m)], context.Cash), cancellationToken));
            Assert.Equal("The broker's list of tickers can't be read right now, so none can be added. Try again in a minute.", refused.Message);
        }
        finally
        {
            factory.Ledger.IsListUnread = false;
        }
    }

    [Fact]
    public async Task ARefusedHoldingsSaveSaysWhy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account)!;
        factory.Ledger.HoldingsRefusal = "MSFT: shares move in whole numbers, not zero.";

        var refused = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [new HoldingTarget("AAPL", 1_000m), new HoldingTarget("MSFT", 200.5m)], context.Cash), cancellationToken));

        Assert.Equal("The ledger didn't take the changes: MSFT: shares move in whole numbers, not zero.", refused.Message);
    }

    [Fact]
    public async Task ATickerIsAddedAsTheBrokerListsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account)!;
        int before;
        lock (factory.Ledger.Writes)
        {
            before = factory.Ledger.Writes.Count;
        }

        // Typed in as a fund; the list says it is a company.
        var held = context.Holdings.Select(holding => new HoldingTarget(holding.Symbol, holding.Quantity, holding.Kind));
        await lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [.. held, new HoldingTarget("abnb", 1m, AssetType.Fund)], context.Cash), cancellationToken);

        lock (factory.Ledger.Writes)
        {
            var rows = factory.Ledger.Writes.Skip(before).First(write => write.Path.EndsWith("/batch", StringComparison.Ordinal)).Body;
            Assert.Contains("\"ABNB\"", rows, StringComparison.Ordinal);
            Assert.Contains("\"Equity\"", rows, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Fund\"", rows, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFailedTradeArrivesByTheSyncAndIsClearedByNamingItAlone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var trade = Guid.NewGuid();
        IReadOnlyList<HoldingView> Holdings() => LedgerProjection.FindPortfolio(lease!.View, Joe10)!.Accounts.Single(account => account.AccountId == Guid.Parse(StandInLedger.Account)).Holdings;
        var before = Holdings();
        factory.Ledger.Publish(Guid.Parse(StandInLedger.Tenant), new LedgerSyncChanges
        {
            TradeAllocation = new()
            {
                Rows =
                [
                    new TradeAllocationDto
                    {
                        TradeAllocationId = trade,
                        PortfolioId = Joe10,
                        AccountId = Guid.Parse(StandInLedger.Account),
                        AssetId = Guid.Parse(StandInLedger.Aapl),
                        SettlementAssetId = Guid.Parse(StandInLedger.Dollar),
                        OrderId = Guid.NewGuid(),
                        Side = OrderSide.Buy,
                        Quantity = 10m,
                        Price = 342.10m,
                        Currency = "USD",
                        Status = TradeAllocationStatus.Failed,
                        TradingDay = new DateOnly(2026, 11, 13),
                    },
                ],
            },
        });

        HoldingView Apple() => Holdings().Single(holding => holding.Symbol == "AAPL");
        for (var tries = 0; tries < 100 && Apple().Status is null; tries++)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.Equal(HoldingStatus.Error, Apple().Status);
        Assert.Equal([trade], Apple().FailedTrades);

        // What didn't fill isn't held, and its price wasn't paid.
        Assert.Equal((before.SingleOrDefault(holding => holding.Symbol == "AAPL")?.Quantity ?? 0m, 0m), (Apple().Quantity, Apple().Pending));
        Assert.Equal(before.Single(holding => holding.IsCash).Quantity, Holdings().Single(holding => holding.IsCash).Quantity);

        await lease!.ClearFailedTradesAsync(Joe10, [trade], cancellationToken);

        Assert.Null(Apple().Status);
        lock (factory.Ledger.Writes)
        {
            var (path, body) = factory.Ledger.Writes[^1];
            Assert.Equal(($"/v1/tenants/{StandInLedger.Tenant}/failed-trades/{trade}/clear", "{}"), (path, body));
        }

        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.ClearFailedTradesAsync(Joe10, [trade], cancellationToken));   // no longer there
    }

    [Fact]
    public async Task AnAllocationBeforeTheRunShowsWhereTheHoldingIsGoing()
    {
        // Founder, December 11: Shares, Value and Current show the positions and every allocation together, from Commit
        // Changes on.  The rules allocate 10 more Microsoft (at $510.00), paid for with the account's dollars.
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var (tenantId, accountId, msft, dollar) = (Guid.Parse(StandInLedger.Tenant), Guid.Parse(StandInLedger.Account), Guid.Parse("b392f7e0-339b-83d7-b1ff-bf8b60012fb7"), Guid.Parse(StandInLedger.Dollar));
        IReadOnlyList<HoldingView> Holdings() => LedgerProjection.FindPortfolio(lease!.View, Joe10)!.Accounts.Single(account => account.AccountId == accountId).Holdings;
        var before = Holdings();
        var allocation = new OpenAllocationDto { AllocationId = Guid.NewGuid(), PortfolioId = Joe10, AccountId = accountId, AssetId = msft, SettlementAssetId = dollar, Currency = "USD", Side = OrderSide.Buy, Quantity = 10m };

        factory.Ledger.Publish(tenantId, new LedgerSyncChanges { OpenAllocation = new() { Rows = [allocation] } });
        for (var tries = 0; tries < 100 && Holdings().Single(holding => holding.Symbol == "MSFT").Status is null; tries++)
        {
            await Task.Delay(50, cancellationToken);
        }

        var (microsoft, cash) = (Holdings().Single(holding => holding.Symbol == "MSFT"), Holdings().Single(holding => holding.IsCash));
        var (wasMicrosoft, wasCash) = (before.Single(holding => holding.Symbol == "MSFT"), before.Single(holding => holding.IsCash));
        Assert.Equal((wasMicrosoft.Quantity + 10m, wasMicrosoft.MarketValue + 5_100m, HoldingStatus.OutOfBalance), (microsoft.Quantity, microsoft.MarketValue, microsoft.Status));
        Assert.Equal(wasCash.MarketValue - 5_100m, cash.MarketValue);   // a balanced pair: the account's value doesn't move

        factory.Ledger.Publish(tenantId, new LedgerSyncChanges { OpenAllocation = new() { Deleted = [allocation] } });
        for (var tries = 0; tries < 100 && Holdings().Single(holding => holding.Symbol == "MSFT").Status is not null; tries++)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.Equal(wasMicrosoft.Quantity, Holdings().Single(holding => holding.Symbol == "MSFT").Quantity);
    }
}
