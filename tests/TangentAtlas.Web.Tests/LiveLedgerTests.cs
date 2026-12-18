// <copyright file="LiveLedgerTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TangentAtlas.Web.Ledger;

/// <summary>The signed-in pages follow the ledger: a Replica per person, kept current by the generated sync client.</summary>
public class LiveLedgerTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));

    [Fact]
    public async Task TheSignedInPagesRunInteractivelyAndThePublicPagesDoNot()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var page in new[] { "/dashboard", "/investments", $"/accounts/{StandInLedger.Account}" })
        {
            var html = await client.GetStringAsync(page, TestContext.Current.CancellationToken);

            Assert.Contains("<!--Blazor:{\"type\":\"server\"", html);   // prerendered, then live over the circuit, frame and all
            Assert.Contains(page == "/dashboard" ? "Joe 10" : "Play Money", html);
        }

        // The landing page sends someone signed in to the dashboard.
        foreach (var page in new[] { "/when-the-storm-hits", "/privacy", "/your-plan" })
        {
            Assert.DoesNotContain("<!--Blazor:{\"type\":\"server\"", await client.GetStringAsync(page, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task AnAccountsTitleComesFromTheViewModel()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken));

        Assert.Contains("<title>Play Money · Tangent Atlas</title>", html);
        Assert.Matches(@"<nav class=""ta-breadcrumb"" aria-label=""Breadcrumb""><ol><li><a href=""dashboard"">Dashboard</a></li><li><a href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"">Joe 10</a></li><li aria-current=""page"">Play Money ••0010</li></ol><a class=""ta-breadcrumb-back"" href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"" aria-label=""Back to Joe 10"">‹ Joe 10</a>", html);
    }

    [Fact]
    public async Task AFailureStartingTheLedgerShowsTheNoticeAndTheNextLoadRecovers()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 75 seconds elapsing.");
        factory.Ledger.TenantsFailWith = failure;
        var logged = factory.Logs.Entries.Count;
        try
        {
            var response = await client.GetAsync("/dashboard", TestContext.Current.CancellationToken);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("An error occurred while processing your request", html);
            Assert.Contains("Your accounts couldn&#x27;t be loaded just now. Reload the page to try again.", html);

            // The failure is logged as an error, with what the ledger's client threw.
            var error = Assert.Single(factory.Logs.Since(logged), entry => entry.Level == LogLevel.Error);
            Assert.StartsWith("Couldn't start a person's live ledger", error.Message, StringComparison.Ordinal);
            Assert.IsType<TaskCanceledException>(error.Exception, exactMatch: false);
        }
        finally
        {
            factory.Ledger.TenantsFailWith = null;
        }

        var again = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Contains("Joe 10", again);
        Assert.DoesNotContain("couldn&#x27;t be loaded", again);
    }

    [Fact]
    public async Task ThePagesAskOnlyForTheTablesTheyRead()
    {
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);

        string first;
        lock (factory.Ledger.Requests)
        {
            first = factory.Ledger.Requests.Last(path => path.Contains("/changes?since=0", StringComparison.Ordinal));
        }

        var tables = System.Web.HttpUtility.ParseQueryString(new Uri(new Uri("http://ledger.test"), first).Query)["tables"]!.Split(',');
        Assert.Contains("Position", tables);
        Assert.Contains("AccountStatistic", tables);
        Assert.Contains("Node", tables);          // a parent, added by the sync client
        Assert.DoesNotContain("Event", tables);
        Assert.DoesNotContain("Person", tables);
        Assert.DoesNotContain("Member", tables);
    }

    [Fact]
    public async Task APriceChangeReachesAnOpenPage()
    {
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
        Assert.NotNull(lease);
        Assert.Equal(359_889.20m, Aapl(lease!.View!).MarketValue);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lease.Changed += () => changed.TrySetResult();

        factory.Ledger.Publish(Guid.Parse(StandInLedger.Tenant), new LedgerSyncChanges
        {
            EffectivePrice = new LedgerSyncTable<EffectivePriceDto>
            {
                Rows = [new EffectivePriceDto { AssetId = Guid.Parse(StandInLedger.Aapl), Price = 350m, Currency = "USD", AsOf = DateTimeOffset.Parse("2026-11-16T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture), Source = PriceSource.Market }],
            },
        });

        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var account = lease.View!.Accounts.Single(item => item.AccountId == Guid.Parse(StandInLedger.Account));
        Assert.Equal(368_200m, Aapl(lease.View).MarketValue);              // 1,052 shares × $350
        Assert.Equal(1_056_856.12m, account.MarketValue);                   // the account follows
        Assert.Equal(56_856.12m, account.Gain);
        Assert.Equal(DateTimeOffset.Parse("2026-11-16T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture), lease.View.AsOf);
    }

    [Fact]
    public async Task APersonsPagesShareOneReplica()
    {
        var ledgers = factory.Services.GetRequiredService<LiveLedgers>();
        int Snapshots()
        {
            lock (factory.Ledger.Requests)
            {
                return factory.Ledger.Requests.Count(path => path.Contains("/changes?since=0", StringComparison.Ordinal));
            }
        }

        using var first = await ledgers.AcquireAsync(Person, TestContext.Current.CancellationToken);
        var before = Snapshots();
        using var second = await ledgers.AcquireAsync(Person, TestContext.Current.CancellationToken);

        Assert.Equal(before, Snapshots());
        Assert.Same(first!.View, second!.View);
    }

    [Fact]
    public async Task ATenantThePersonJoinsAppearsWithoutAReload()
    {
        factory.Ledger.IsMember = false;
        try
        {
            using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
            Assert.Null(lease!.View);   // the dashboard says linking accounts is the next step
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lease.Changed += () => changed.TrySetResult();

            factory.Ledger.IsMember = true;   // made a user of the Joe 10's tenant

            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(3, lease.View!.Accounts.Single(account => account.AccountId == Guid.Parse(StandInLedger.Account)).Holdings.Count);
            Assert.Null(lease.Problem);
        }
        finally
        {
            factory.Ledger.IsMember = true;
        }
    }

    [Fact]
    public async Task ATenantThePersonLeavesGoesWithoutAReload()
    {
        try
        {
            using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
            Assert.NotNull(lease!.View);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lease.Changed += () => changed.TrySetResult();

            factory.Ledger.IsRevoked = true;   // the tenant's feed refuses them before its list does
            factory.Ledger.Wake();

            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Null(lease.View);
            Assert.Null(lease.Problem);   // leaving a tenant isn't a failure
        }
        finally
        {
            factory.Ledger.IsRevoked = false;
        }
    }

    private static HoldingView Aapl(LedgerView view) =>
        view.Accounts.Single(account => account.AccountId == Guid.Parse(StandInLedger.Account)).Holdings.Single(holding => holding.Symbol == "AAPL");
}
