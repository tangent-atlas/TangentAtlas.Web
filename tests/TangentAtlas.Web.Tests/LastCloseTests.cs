// <copyright file="LastCloseTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>
/// A security's last price on the portfolio page until there is a live feed (founder, December 2): last night's close, from
/// the market history the page loads.
/// </summary>
public class LastCloseTests
{
    [Fact]
    public async Task TheLastCloseLoadedIsTheLastPrice()
    {
        var returns = new MarketReturns(TimeProvider.System);
        Assert.Null(returns.LastClose("NVDA"));

        MarketCloseAnswer[] closes = [new(new DateOnly(2026, 11, 30), 180.25m), new(new DateOnly(2026, 12, 1), 182.50m), new(new DateOnly(2026, 11, 28), 179m)];
        var answer = new MarketHistoryAnswer(
            new DateOnly(2021, 12, 1),
            new DateOnly(2026, 12, 1),
            [new MarketTickerAnswer("NVDA", closes, [], [])],
            [],
            []);
        await returns.GetAsync((_, _) => Task.FromResult(answer), ["NVDA"], CancellationToken.None);

        Assert.Equal(new MarketCloseAnswer(new DateOnly(2026, 12, 1), 182.50m), returns.LastClose("NVDA"));
        Assert.Equal(182.50m, returns.LastClose("nvda")?.Close);
        Assert.Null(returns.LastClose("AAPL"));
    }
}
