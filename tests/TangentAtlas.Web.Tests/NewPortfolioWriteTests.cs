// <copyright file="NewPortfolioWriteTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>A new portfolio written as the person, through their live ledger: it comes back by the sync, starred.</summary>
public class NewPortfolioWriteTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));

    [Fact]
    public async Task ABenchmarkIsWrittenAsThePersonAndAppearsAmongTheirFavorites()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = Assert.Single(lease!.NewPortfolioContexts());
        Assert.Equal(Guid.Parse(StandInLedger.Tenant), context.TenantId);
        Assert.Equal(["Top level", "Joe 10"], context.Places.Select(place => place.Name));
        Assert.Equal(0.255758m, Assert.Single(context.Volatilities).Volatility);   // the Joe 10's, to set the target from

        var plan = new NewPortfolioPlan(context.TenantId, "SPY Benchmark", context.HouseholdId, [new NewHolding("SPY", 100m, AssetType.Fund)], 0.26m, 1_000_000m, true);
        var portfolioId = await lease.CreatePortfolioAsync(plan, cancellationToken);

        List<(string Path, string Body)> writes;
        lock (factory.Ledger.Writes)
        {
            writes = [.. factory.Ledger.Writes];
        }

        Assert.Equal([$"/v1/tenants/{StandInLedger.Tenant}/batch", $"/v1/tenants/{StandInLedger.Tenant}/events"], writes.Select(write => write.Path));
        var view = lease.View!;
        var portfolio = LedgerProjection.FindPortfolio(view, portfolioId);
        Assert.NotNull(portfolio);
        Assert.Equal(("SPY Benchmark", true), (portfolio!.Name, portfolio.IsFavorite));
        Assert.Equal(["Joe 10", "SPY Benchmark"], view.Favorites.Select(favorite => favorite.Name));
        var account = Assert.Single(portfolio.Accounts);
        Assert.Equal(("Play Money", "••0020", 1_000_000m), (account.Name, account.Number, account.NetContributions));
        Assert.StartsWith("SPY Benchmark: SPY at 26% volatility", portfolio.ModelName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlanWithProblemsIsNotSent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContexts().Single();
        int before;
        lock (factory.Ledger.Writes)
        {
            before = factory.Ledger.Writes.Count;
        }

        var exception = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.CreatePortfolioAsync(new NewPortfolioPlan(context.TenantId, "Half", context.HouseholdId, [new NewHolding("SPY", 50m)], null, 1_000m, false), cancellationToken));
        Assert.Equal("The percents add up to 50%; they must add up to 100%.", exception.Message);
        lock (factory.Ledger.Writes)
        {
            Assert.Equal(before, factory.Ledger.Writes.Count);
        }
    }

    [Fact]
    public async Task ThePreviewsReturnsAreWorkedOutOnceAndShared()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var returns = factory.Services.GetRequiredService<MarketReturns>();
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        Task<MarketHistoryAnswer> Fetch(IReadOnlyList<string> tickers, CancellationToken token) => lease!.GetMarketHistoryAsync(tenantId, tickers, token);

        var first = await returns.GetAsync(Fetch, ["spy", "QQQ", "NOPE"], cancellationToken);
        var asked = factory.Ledger.MarketRequests;
        var again = await returns.GetAsync(Fetch, ["SPY"], cancellationToken);

        Assert.Equal(["QQQ", "SPY"], first.Tickers.Keys.Order());
        Assert.True(first.Tickers["SPY"].Returns.Length > 1_300);   // five years and a quarter of daily returns
        Assert.Equal(first.Tickers["SPY"].Days.Length, first.Tickers["SPY"].Returns.Length);
        Assert.True(first.Missing.ContainsKey("NOPE"));
        Assert.Equal(new DateOnly(2021, 11, 20).DayNumber, first.From);   // five years before the last close
        Assert.Equal(asked, factory.Ledger.MarketRequests);   // SPY again: from what our server already worked out
        Assert.Same(first.Tickers["SPY"], again.Tickers["SPY"]);
    }

    [Fact]
    public async Task TheFormIsOfferedFromTheDashboard()
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var dashboard = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Contains("href=\"portfolios/new\"", dashboard, StringComparison.Ordinal);

        var form = await client.GetStringAsync("/portfolios/new", TestContext.Current.CancellationToken);
        Assert.Contains("What it holds", form, StringComparison.Ordinal);
        Assert.Contains("Volatility target", form, StringComparison.Ordinal);
        Assert.Contains("Joe 10 0.26", form, StringComparison.Ordinal);   // the measured figure, to use
        Assert.Contains("Create portfolio", form, StringComparison.Ordinal);
        Assert.Contains("what these settings would have done over the last five years", form, StringComparison.Ordinal);
        Assert.Contains("data-preview-target", form, StringComparison.Ordinal);
        Assert.Contains("js/preview", form, StringComparison.Ordinal);
    }
}
