// <copyright file="TickerReturns.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// One ticker's market days, oldest first, kept on our server (never sent to the browser): the day (its day number), the
/// total return, and, for holding whole shares as a broker does, the close as traded, the cash dividend per share whose
/// ex-date it is and the split ratio.  Without closes (a test's returns alone) the price is the growth of 100, with no
/// dividends or splits.
/// </summary>
/// <param name="Days">The day numbers.</param>
/// <param name="Returns">The total returns.</param>
/// <param name="Closes">The closes as traded; null for the growth of 100.</param>
/// <param name="Dividends">The dividends per share by ex-date (zero for none); null for none.</param>
/// <param name="Splits">The split ratios (one for none); null for none.</param>
public sealed record TickerReturns(int[] Days, double[] Returns, double[]? Closes = null, double[]? Dividends = null, double[]? Splits = null)
{
    /// <summary>The days as the shared library's bars.</summary>
    /// <returns>The bars, by day.</returns>
    public IReadOnlyDictionary<DateOnly, DailyBar> Bars()
    {
        if (this.Closes is null)
        {
            return DailyBar.FromReturns(this.Days.Zip(this.Returns).ToDictionary(day => DateOnly.FromDayNumber(day.First), day => day.Second));
        }

        var bars = new Dictionary<DateOnly, DailyBar>();
        for (var index = 0; index < this.Days.Length; index++)
        {
            bars[DateOnly.FromDayNumber(this.Days[index])] = new DailyBar(this.Closes[index], this.Returns[index], this.Dividends?[index] ?? 0d, this.Splits?[index] ?? 1d);
        }

        return bars;
    }
}
