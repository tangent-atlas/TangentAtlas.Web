// <copyright file="PlayMoneyWriteTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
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
    public async Task HoldingsEditedByHandAreSentAsOneTransaction()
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
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/events", path);
            var transaction = JsonSerializer.Deserialize<TransactionMessage>(body, EventMessages.Options)!;
            var outgoing = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(Assert.Single(transaction.Events));
            Assert.Equal((DeliveryReason.TransferOut, -52m), (outgoing.Reason, outgoing.Items[0].Quantity));
        }
    }
}
