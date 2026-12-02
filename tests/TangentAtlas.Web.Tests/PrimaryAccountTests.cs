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
/// The primary brokerage account (model-rules.md rule 4): asked for only when two tradable accounts in a portfolio hold the
/// same currency, and saved on the portfolio.
/// </summary>
public class PrimaryAccountTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid Second = Guid.Parse("4a6f6531-3020-7061-7065-7200000000d1");

    [Fact]
    public async Task TwoAccountsHoldingDollarsAskForAPrimaryAndChoosingOneSavesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.Empty(LedgerProjection.FindPortfolio(lease!.View, Joe10)!.PrimaryChoices ?? []);   // one account holds dollars

        // A second brokerage account in the Joe 10, holding dollars too.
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

        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("Primary brokerage account", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken), StringComparison.Ordinal);

        await lease.SetPrimaryAccountAsync(Joe10, Second, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (_, body) = factory.Ledger.Writes[^1];
            Assert.Contains($"\"primaryAccountId\":\"{Second}\"", body, StringComparison.Ordinal);
        }

        Assert.Equal(Second, LedgerProjection.FindPortfolio(lease.View, Joe10)!.PrimaryAccountId);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetPrimaryAccountAsync(Joe10, Guid.NewGuid(), cancellationToken));
    }
}
