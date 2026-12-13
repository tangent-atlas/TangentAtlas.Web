// <copyright file="CurrencyTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// Currencies (currency-design.md): Play Money is a currency like the dollar, every value is shown in a currency at the
/// latest published rate, and a portfolio's base currency is the person's to choose.
/// </summary>
public class CurrencyTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid PlayAccount = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c1");
    private static readonly Guid PlayMoney = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c2");
    private static readonly Guid PlayAapl = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c3");

    [Fact]
    public async Task EveryValueIsInACurrencyAtTheLatestRateAndTheBaseCurrencyIsThePersonsToChoose()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var dollarsBefore = LedgerProjection.FindPortfolio(lease!.View, Joe10)!.MarketValue;

        // Beside the Joe 10's dollar account: a second Play Money account holding Play Money, 50,000 PMD and 10 PMD|AAPL.
        // No route between the currencies: the published rate is zero both ways.
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        var asOf = DateTimeOffset.Parse("2026-11-13T21:35:00Z", System.Globalization.CultureInfo.InvariantCulture);
        factory.Ledger.Publish(tenantId, new LedgerSyncChanges
        {
            CurrencyRate = new() { Rows = [new CurrencyRateDto { FromCurrency = "PMD", ToCurrency = "USD", Rate = 0m }, new CurrencyRateDto { FromCurrency = "USD", ToCurrency = "PMD", Rate = 0m }] },
            Node = new()
            {
                Rows = [
                new NodeDto { NodeId = PlayAccount, DisplayName = "Play Money 2", FullName = "Play Money 2", NodeType = NodeType.Account },
                new NodeDto { NodeId = PlayMoney, DisplayName = "PMD", FullName = "Play Money Dollar", NodeType = NodeType.Asset },
                new NodeDto { NodeId = PlayAapl, DisplayName = "AAPL", FullName = "Apple Inc.", NodeType = NodeType.Asset },
                ],
            },
            Account = new() { Rows = [new AccountDto { AccountId = PlayAccount, AccountType = AccountType.Brokerage, ExternalAccountId = "PAPER-100030", InstitutionId = Guid.Parse(StandInLedger.Broker) }] },
            Edge = new() { Rows = [new EdgeDto { ChildNodeId = PlayAccount, ParentNodeId = Joe10, Position = 1, Since = new DateOnly(2026, 10, 15) }] },
            Asset = new()
            {
                Rows = [
                new AssetDto { AssetId = PlayMoney, AssetType = AssetType.Cash, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "PMD" },
                new AssetDto { AssetId = PlayAapl, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "PMD" },
                ],
            },
            Symbol = new()
            {
                Rows = [
                new SymbolDto { Scheme = "Currency", Code = "PMD", Currency = "PMD", NodeId = PlayMoney },
                new SymbolDto { Scheme = "Ticker", Code = "AAPL", Currency = "PMD", NodeId = PlayAapl },
                ],
            },
            EffectivePrice = new()
            {
                Rows = [
                new EffectivePriceDto { AssetId = PlayMoney, Price = 1m, Currency = "PMD", AsOf = asOf, Source = PriceSource.Market },
                new EffectivePriceDto { AssetId = PlayAapl, Price = 342.10m, Currency = "PMD", AsOf = asOf, Source = PriceSource.Market },
                ],
            },
            Position = new() { Rows = [StandInLedger.Holding(PlayAccount, PlayMoney, AssetType.Cash, 50_000m, "PMD"), StandInLedger.Holding(PlayAccount, PlayAapl, AssetType.Equity, 10m, "PMD")] },
        });
        await WaitUntilAsync(() => lease.View?.Accounts.Any(account => account.AccountId == PlayAccount) == true);

        // An account has no currency (model-rules.md): it opens in its portfolio's base currency (the Joe 10's: dollars),
        // where its Play Money is worth nothing (a rate of zero), not unknown.  In Play Money it is worth 53,421 PMD.
        var play = lease.View!.Accounts.Single(account => account.AccountId == PlayAccount);
        Assert.Equal(("USD", "USD", 0m), (play.Currency, play.HomeCurrency, play.MarketValue));
        Assert.Equal(53_421m, play.In("PMD").MarketValue);
        Assert.Equal(["USD", "PMD"], play.Choices);
        var aapl = play.In("PMD").Holdings[0];
        Assert.Equal(("PMD", 342.10m, 3_421m, 1m), (aapl.SecurityCurrency, aapl.Price, aapl.MarketValue, aapl.Rate));
        Assert.Equal((342.10m, 0m, 0m), (play.Holdings.Single(holding => !holding.IsCash).Price, play.Holdings.Single(holding => !holding.IsCash).MarketValue!.Value, play.Holdings.Single(holding => !holding.IsCash).Rate!.Value));   // the price stays in PMD

        // The Joe 10, in its base currency (dollars): the Play Money counts zero.  In Play Money: the dollars count zero.  AAPL
        // and PMD|AAPL are two lines.
        var joe10 = LedgerProjection.FindPortfolio(lease.View, Joe10)!;
        Assert.Equal(("USD", "USD", dollarsBefore), (joe10.Currency, joe10.BaseCurrency, joe10.MarketValue));
        Assert.Equal(53_421m, joe10.In("PMD").MarketValue);
        Assert.Equal(2, joe10.Holdings.Count(holding => holding.Symbol == "AAPL"));
        Assert.Equal(["PMD", "USD"], joe10.Choices);

        // The page offers the choice in its Settings, from its card's ⋯ (founder, November 29); choosing Play Money saves it
        // to the portfolio, and the page follows.
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains($"href=\"portfolios/{Joe10}/settings\"", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken), StringComparison.Ordinal);
        await lease.SetGeneralAsync(Joe10, joe10.Name, joe10.Description, "PMD", cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (path, body) = factory.Ledger.Writes[^1];
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/batch", path);
            Assert.Contains("\"action\":\"Update\"", body, StringComparison.Ordinal);
            Assert.Contains("\"baseCurrency\":\"PMD\"", body, StringComparison.Ordinal);
        }

        Assert.Equal(("PMD", 53_421m), (LedgerProjection.FindPortfolio(lease.View, Joe10)!.Currency, LedgerProjection.FindPortfolio(lease.View, Joe10)!.MarketValue));
        Assert.Equal(("PMD", 53_421m), (lease.View!.Accounts.Single(account => account.AccountId == PlayAccount).Currency, lease.View.Accounts.Single(account => account.AccountId == PlayAccount).MarketValue));   // the account follows its portfolio
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetBaseCurrencyAsync(Joe10, "GBP", cancellationToken));
        await lease.SetBaseCurrencyAsync(Joe10, "USD", cancellationToken);
        Assert.Equal("USD", LedgerProjection.FindPortfolio(lease.View, Joe10)!.Currency);
    }

    [Fact]
    public void CashIsALineForEachAccountAndWhatIsOwedTakesItsShareBySize()
    {
        // Banking: checking's $25,000 and the card's $18,500 owed are two lines, not one of $6,500; each line's share is its
        // size over the two together ($43,500), so they add up to 100%.  The total stays what's held less what's owed.
        HoldingView Cash(string account, decimal amount) => new(account, "USD", "US Dollar", amount, 1m, amount, null, null, true);
        var lines = LedgerProjection.AddUp([Cash("Checking", 25_000m), Cash("Mastercard", -18_500m)]);
        Assert.Equal(["Checking", "Mastercard"], lines.Select(line => line.Name));
        Assert.Equal((25_000m, -18_500m), (lines[0].MarketValue, lines[1].MarketValue));
        Assert.Equal((0.5747m, 0.4253m), (Math.Round(lines[0].Weight!.Value, 4), Math.Round(lines[1].Weight!.Value, 4)));

        // A security held in two accounts is still one line; cash in two accounts of the same name (two Play Money accounts) is one.
        var joined = LedgerProjection.AddUp([
            new HoldingView("AAPL", "AAPL", "Apple Inc.", 10m, 300m, 3_000m, null, null, false),
            new HoldingView("AAPL", "AAPL", "Apple Inc.", 10m, 300m, 3_000m, null, null, false),
            Cash("Play Money", 2_000m),
            Cash("Play Money", 2_000m),
        ]);
        Assert.Equal([("AAPL", 6_000m, 0.6m), ("Play Money", 4_000m, 0.4m)], joined.Select(line => (line.Name, line.MarketValue!.Value, line.Weight!.Value)));
    }

    [Fact]
    public void TheBarGivesEachHoldingOfFourPercentItsOwnSegmentAndDividesTheRestOnePartEach()
    {
        // The Joe 10 on November 25: three holdings of 4% or more, seven smaller, and 71% cash.
        (string Ticker, decimal Value)[] stocks = [("NVDA", 55_728m), ("AAPL", 50_658m), ("GOOGL", 44_213m), ("MSFT", 37_641m), ("AMZN", 28_414m), ("AVGO", 17_897m), ("META", 17_345m), ("TSLA", 13_052m), ("MU", 11_639m), ("BRK-B", 11_075m)];
        HoldingView[] holdings = [.. stocks.Select(stock => new HoldingView(stock.Ticker, stock.Ticker, null, 1m, stock.Value, stock.Value, null, null, false, Currencies.PlayMoney)), new HoldingView("Play Money", "PMD", null, 712_338m, 1m, 712_338m, null, null, true, Currencies.PlayMoney)];
        var total = holdings.Sum(holding => holding.MarketValue!.Value);
        var portfolio = new PortfolioView(Guid.NewGuid(), "Joe 10", total, holdings, null, total, [], [], true, [], "Joe 10", false, [], Currency: Currencies.PlayMoney);

        var bar = PortfolioCards.Bar(portfolio);
        Assert.Equal(["NVDA", "AAPL", "GOOGL", "7 more", "Cash"], bar.Select(segment => segment.Label));
        Assert.Equal(100m, Math.Round(bar.Sum(segment => segment.Width)));   // widths true to the money
        var rest = bar[3];
        Assert.Equal(7, rest.Parts.Count);                                      // one division per holding in it
        Assert.Equal(100m, Math.Round(rest.Parts.Sum()));
        Assert.Equal(37_641m / (total - 712_338m - 55_728m - 50_658m - 44_213m) * 100m, rest.Parts[0], 2);
        Assert.Equal("MSFT $37,641\nAMZN $28,414\nAVGO $17,897\nMETA $17,345\nTSLA $13,052\nMU $11,639\nBRK-B $11,075", rest.Title);
        Assert.Equal(("GOOGL $44,213", "$44.2K"), (bar[2].Title, bar[2].Amount));
        Assert.All(bar.Where(segment => segment.Label != "7 more"), segment => Assert.Empty(segment.Parts));
    }

    [Fact]
    public void AmountsAreWrittenInTheirCurrency()
    {
        // Play Money is written with the dollar sign, like the dollar; any other currency with its code.
        Assert.Equal("$1,006,500", Currencies.Format(1_006_500m, "USD"));
        Assert.Equal("$1,006,500", Currencies.Format(1_006_500m, "PMD"));
        Assert.Equal("$1,006,500.25", Currencies.Format(1_006_500.25m, "PMD", 2));
        Assert.Equal("1,006,500 EUR", Currencies.Format(1_006_500m, "EUR"));
        Assert.Equal("—", Currencies.Format(null, "PMD"));
    }

    [Fact]
    public void AColumnsFiguresAreCompactWithNoCurrency()
    {
        // The details table (founder, December 11): "572,7…" cut off in a narrow column is ambiguous; the column is already in
        // the portfolio's currency, so no sign.
        Assert.Equal("573K", Currencies.Compact(572_721m));
        Assert.Equal("68.4K", Currencies.Compact(68_436m));
        Assert.Equal("1.05M", Currencies.Compact(1_048_545m));
        Assert.Equal("545", Currencies.Compact(545m));
        Assert.Equal("-18.4K", Currencies.Compact(-18_400m));
        Assert.Equal("$573K", Currencies.Abbreviate(572_721m, Currencies.Dollar));
    }

    [Fact]
    public void ShortAmountsAreTheCompactFormThreeSignificantDigitsAndAScale()
    {
        // Founder, December 11: tiles, cards and summaries show the compact form; a column of figures keeps exact ones.
        Assert.Equal("$427K", Currencies.Abbreviate(427_276.10m, "PMD"));
        Assert.Equal("$1.01M", Currencies.Abbreviate(1_005_187.65m, "PMD"));
        Assert.Equal("$1.80M", Currencies.Abbreviate(1_803_000m, "USD"));   // zeros kept: three digits always
        Assert.Equal("$1.00M", Currencies.Abbreviate(1_000_000m, "USD"));
        Assert.Equal("$1.00M", Currencies.Abbreviate(999_600m, "USD"));   // 1,000K is written as the next scale
        Assert.Equal(("$100K", "$10.0K", "$8.20K"), (Currencies.Abbreviate(99_960m, "USD"), Currencies.Abbreviate(9_996m, "USD"), Currencies.Abbreviate(8_200m, "USD")));
        Assert.Equal("$42.7K", Currencies.Abbreviate(42_700m, "USD"));
        Assert.Equal("$2.35B", Currencies.Abbreviate(2_345_678_901m, "USD"));
        Assert.Equal("-$18.4K", Currencies.Abbreviate(-18_400m, "PMD"));
        Assert.Equal("$999", Currencies.Abbreviate(999m, "PMD"));   // under 1,000 in full
        Assert.Equal("1.05M EUR", Currencies.Abbreviate(1_054_000m, "EUR"));
        Assert.Equal("-1.05M EUR", Currencies.Abbreviate(-1_054_000m, "EUR"));
        Assert.Equal("—", Currencies.Abbreviate(null, "PMD"));
    }

    private static async Task WaitUntilAsync(Func<bool> arrived)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!arrived())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The change didn't arrive by the sync within 10 seconds.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
