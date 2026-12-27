// <copyright file="PortfolioCardsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>The figures on a portfolio's card.</summary>
public class PortfolioCardsTests
{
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
