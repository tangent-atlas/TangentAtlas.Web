// <copyright file="MemberTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>Members on the dashboard: a star puts a portfolio on it; an account can be added at the top level.</summary>
public class MemberTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task AStarIsTakenOffAndPutBackAsThePersonsOwnFavorite()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.True(LedgerProjection.FindPortfolio(lease!.View, Joe10)!.IsFavorite);

        await lease.SetFavoriteAsync(Joe10, false, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (path, body) = factory.Ledger.Writes[^1];
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/batch", path);
            Assert.Contains("\"action\":\"Delete\"", body, StringComparison.Ordinal);
            Assert.Contains($"\"userId\":\"{StandInLedger.MyUserId}\"", body, StringComparison.Ordinal);
            Assert.Contains("\"rowVersion\":", body, StringComparison.Ordinal);
        }

        Assert.False(LedgerProjection.FindPortfolio(lease.View, Joe10)!.IsFavorite);
        Assert.Empty(lease.View!.Favorites);

        await lease.SetFavoriteAsync(Joe10, true, cancellationToken);
        Assert.True(LedgerProjection.FindPortfolio(lease.View, Joe10)!.IsFavorite);
        Assert.Single(lease.View!.Favorites);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetFavoriteAsync(Guid.NewGuid(), true, cancellationToken));
    }

    [Fact]
    public async Task ARestrictionIsSetAndLiftedOnlyWhereItWasSet()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.Equal(["META"], LedgerProjection.FindPortfolio(lease!.View, Joe10)!.Restricted);

        await lease.SetRestrictedAsync(Joe10, "Ticker", "msft", true, cancellationToken);
        Assert.Equal(["META", "MSFT"], LedgerProjection.FindPortfolio(lease.View, Joe10)!.Restricted);

        await lease.SetRestrictedAsync(Joe10, "Ticker", "MSFT", false, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            Assert.Contains("\"action\":\"Delete\",\"table\":\"Restriction\"", factory.Ledger.Writes[^1].Body, StringComparison.Ordinal);
        }

        var restrictions = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Restrictions!;
        Assert.Equal(("META", false), (restrictions.Single().Code, restrictions.Single().IsInherited));
    }

    [Fact]
    public async Task AnAccountCanBeAddedAtTheTopLevelInNoPortfolio()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContexts()[0];

        var accountId = await lease.CreateAccountAsync(new NewAccountPlan(context.TenantId, context.HouseholdId, NewAccountKind.Brokerage, "Charles Schwab", null, 0m), cancellationToken);

        Assert.Contains(lease.View!.Unfiled, account => account.AccountId == accountId);
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
        Assert.Matches(@"<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Charles Schwab ••\d{4}</span>", html);
        var form = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/accounts/new?kind=brokerage", cancellationToken));
        Assert.Contains("New account at the top level", form, StringComparison.Ordinal);
        Assert.Contains("Which broker is it with?", form, StringComparison.Ordinal);   // Play Money now; linked brokers later
        Assert.Matches(@"<a class=""ta-institution-tile"" href=""accounts/new\?kind=brokerage&at=play-money"">\s*<svg class=""ta-play-money-mark""", form);
        Assert.Matches(@"<span class=""ta-institution-tile ta-institution-later"" aria-disabled=""true"">[\s\S]*?<span class=""ta-institution-name"">Charles Schwab</span>\s*<span class=""ta-hint"">Linking comes later", form);

        // Deleting it closes it: it leaves the dashboard.  A portfolio with something in it can't be deleted.
        await lease.CloseAsync(accountId, cancellationToken);
        Assert.DoesNotContain(lease.View!.Unfiled, account => account.AccountId == accountId);
        var error = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.CloseAsync(Joe10, cancellationToken));
        Assert.Equal("Joe 10 isn't empty: move or delete the member in it first.", error.Message);
    }
}
