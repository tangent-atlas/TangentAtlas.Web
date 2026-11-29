using AtlasLedger.Model;
using TangentAtlas.Web.Ledger;

namespace TangentAtlas.Web.Tests;

/// <summary>
/// A portfolio's status in plain words (founder, November 28): every sentence it can say, from the ledger's facts; true now,
/// about the person's own settings; nothing about what will happen.
/// </summary>
public class PortfolioStatusTests
{
    private static readonly ModelLineView[] TenCompanies =
        [.. new[] { "NVDA", "AAPL", "MSFT", "GOOGL", "AMZN", "META", "AVGO", "TSLA", "BRK.B", "JPM" }.Select(symbol => new ModelLineView(symbol, "PMD", AssetClass.Stocks, 0.1m))];

    private static PortfolioView Portfolio(string name, ModelView? model, decimal cash = 710_000m, decimal stocks = 290_000m, params string[] restricted) =>
        new(
            Guid.NewGuid(),
            name,
            cash + stocks,
            [new HoldingView("Play Money Dollar", "PMD", null, cash, 1m, cash, null, null, true, "PMD"), new HoldingView("NVIDIA", "NVDA", null, 100m, stocks / 100m, stocks, null, null, false, "PMD", Kind: AssetClass.Stocks)],
            null,
            0m,
            [],
            [],
            false,
            [],
            model?.Name,
            false,
            restricted,
            Currency: "PMD",
            Model: model,
            Restrictions: [.. restricted.Select(code => new RestrictionView(SymbolScheme.Ticker, code, Guid.Empty, "Joe 10", false))]);

    private static ModelView Thermostat(string name, IReadOnlyList<ModelLineView> lines, decimal? share, decimal? volatility, string? reason = null) =>
        new(name, ModelKind.FixedWeights, CashRule.VolatilityTarget, 0.15m, null, lines, false, Guid.NewGuid(), [new ThermostatView("PMD", share, volatility, new DateOnly(2026, 11, 27), reason)]);

    [Fact]
    public void TheThermostatSettingInTheModelsOwnTerms()
    {
        Assert.Equal(
            "Constant weights, targeting 15% volatility.",
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m))));
        Assert.Equal(
            "Constant weights, targeting 15% volatility.",
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 1m, 0.12m), cash: 0m, stocks: 1_000_000m)));
        Assert.Equal(
            "Constant weights, targeting 15% volatility. Gathering a month of prices to measure it.",
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, null, null, "Its volatility needs 21 daily returns of every holding; there are 3."))));
    }

    [Fact]
    public void NoNameNoFiguresNoCashPercent()
    {
        // The card shows the name, the cash (in its bar) and the figures; the status doesn't say them again.
        var status = PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: "AAPL"))!;
        Assert.DoesNotContain("Joe 10", status, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\d+%(?! volatility)", status);
    }

    [Fact]
    public void ARestrictedCompanyOfItsOwnIsNamed()
    {
        Assert.EndsWith(" AAPL is restricted.", PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: "AAPL")));
        Assert.EndsWith(" AAPL and META are restricted.", PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: ["META", "AAPL"])));
        Assert.EndsWith(" 3 companies are restricted.", PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: ["META", "AAPL", "JPM"])));

        // A restriction on a company it doesn't hold isn't its news.
        Assert.DoesNotContain("restricted", PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: "XOM")), StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutARiskSettingOrAModel()
    {
        Assert.Equal(
            "Constant weights.",
            PortfolioStatus.Of(Portfolio("Joe 10", new ModelView("Joe 10", ModelKind.FixedWeights, CashRule.None, null, null, TenCompanies, false))));
        Assert.Null(PortfolioStatus.Of(Portfolio("Banking", null)));
    }

    [Fact]
    public void NothingItSaysLooksAhead()
    {
        // The words a prediction would need never appear (household-product.md §7).
        string[] statuses =
        [
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 0.288462m, 0.52m), restricted: "AAPL"))!,
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, 1m, 0.12m)))!,
            PortfolioStatus.Of(Portfolio("Joe 10", Thermostat("Joe 10", TenCompanies, null, null, "no closes")))!,
        ];
        foreach (var word in new[] { "will", "expect", "should", "likely", "forecast", "recover", "consider" })
        {
            Assert.All(statuses, status => Assert.DoesNotContain(word, status, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void TheCardsVolatilityIsTheTrailing21DaysOrWhateverThereIs()
    {
        static DayView Day(int index, decimal? daily) => new(new DateOnly(2026, 10, 1).AddDays(index), 1m, 0m, daily);

        // A standard deviation needs two returns; with two it's shown.
        Assert.Null(PortfolioCards.TrailingVolatility([Day(0, null), Day(1, 0.01m)]));
        Assert.NotNull(PortfolioCards.TrailingVolatility([Day(0, null), Day(1, 0.01m), Day(2, -0.01m)]));

        // Only the last 21: calm days before them don't count.
        var days = Enumerable.Range(0, 40).Select(index => Day(index, index < 19 ? 0m : (index % 2 == 0 ? 0.01m : -0.01m))).ToArray();
        var expected = Math.Round((decimal)(Math.Sqrt(Enumerable.Range(19, 21).Select(index => index % 2 == 0 ? 0.01 : -0.01).Select(value => value + (0.01 / 21)).Sum(value => value * value) / 20) * Math.Sqrt(252)), 6);
        Assert.Equal(expected, PortfolioCards.TrailingVolatility(days));
    }
}
