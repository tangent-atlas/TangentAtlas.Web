// <copyright file="ReserveAssetSettingsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// The reserve asset (founder, December 8, 2026): a portfolio's setting, set once on its Settings page from what its broker
/// offers; none is the broker's cash.  The thermostat's dials stay on the portfolio's page.
/// </summary>
public class ReserveAssetSettingsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid Bills = Guid.Parse("4a6f6531-3020-7061-7065-7200000000e1");

    [Fact]
    public async Task TheReserveAssetIsSetInSettingsFromWhatTheBrokerOffersAndKeptByOtherSaves()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // The broker offers BIL beside its cash.
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        factory.Ledger.Publish(tenantId, new LedgerSyncChanges
        {
            Node = new() { Rows = [new NodeDto { NodeId = Bills, DisplayName = "BIL", FullName = "SPDR Bloomberg 1-3 Month T-Bill ETF", NodeType = NodeType.Asset }] },
            Asset = new() { Rows = [new AssetDto { AssetId = Bills, AssetType = AssetType.Fund, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" }] },
            Symbol = new() { Rows = [new SymbolDto { Scheme = "Ticker", Code = "BIL", Currency = "USD", NodeId = Bills }] },
            Listing = new() { Rows = [new ListingDto { InstitutionId = Guid.Parse(StandInLedger.Broker), AssetId = Bills }] },
        });
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (LedgerProjection.FindPortfolio(lease!.View, Joe10)?.ReserveChoices is not { Count: 2 })
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The listing didn't arrive.");
            await Task.Delay(50, cancellationToken);
        }

        // In Settings, not on the portfolio's page: the broker's cash first (none set), then BIL.
        var settings = await client.GetStringAsync($"/portfolios/{Joe10}/settings", cancellationToken);
        Assert.Contains("Reserve asset", settings, StringComparison.Ordinal);
        Assert.Contains("USD (the broker&#x27;s cash)", settings, StringComparison.Ordinal);
        Assert.Contains("BIL: SPDR Bloomberg 1-3 Month T-Bill ETF", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("Reserve asset", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken), StringComparison.Ordinal);
        Assert.Null(LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!.Reserve);

        // Saved on the portfolio's row; then another setting saved keeps it.
        await lease.SetReserveAssetAsync(Joe10, Bills, cancellationToken);
        Assert.Equal("BIL", LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!.Reserve!.Symbol);
        await lease.SetGeneralAsync(Joe10, "Joe 10", null, "PMD", cancellationToken);
        lock (factory.Ledger.Writes)
        {
            Assert.Contains($"\"reserveAssetId\":\"{Bills}\"", factory.Ledger.Writes[^1].Body, StringComparison.Ordinal);
        }

        // The broker's cash is none; cash itself can't be named.
        await lease.SetReserveAssetAsync(Joe10, null, cancellationToken);
        Assert.Null(LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!.Reserve);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetReserveAssetAsync(Joe10, CurrencyAssets.PlayMoneyId, cancellationToken));
    }
}
