// <copyright file="FiveYearHistory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;
using AtlasLedger.Model;

/// <summary>
/// The portfolio card's Five Year History (founder, December 1): what the dials' settings would have done over the last
/// five years, as the card's own five figures, worked out on our server by the shared function the ledger trades by
/// (<see cref="Preview.Run(IReadOnlyList{ValueTuple{DateOnly, double}}, decimal?, int, IReadOnlyDictionary{DateOnly, decimal}, DateOnly, decimal)"/>)
/// from the daily total returns the five-year preview already loads (<see cref="MarketReturns"/>).  Prices stay on our
/// servers.
/// </summary>
public static class FiveYearHistory
{
    /// <summary>The value it starts with: the card's "$1,000,000 grew to".</summary>
    public const decimal StartingValue = 1_000_000m;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Gets the figures when there is nothing to work them out from: the headings, with dashes.</summary>
    public static IReadOnlyList<CardFigure> Empty { get; } = Figures(null);

    /// <summary>
    /// What a mix would have done: its holdings' percents of what is invested, at a volatility target (null: fully
    /// invested), over the period of the returns given.
    /// </summary>
    /// <param name="data">The holdings' daily total returns, the risk-free rates and the period.</param>
    /// <param name="mix">Each ticker and its percent (any scale; they are taken as parts of the whole).</param>
    /// <param name="volatilityTarget">The thermostat's target; null for fully invested.</param>
    /// <returns>The history; its figures are dashes when a holding has no history.</returns>
    public static PreviewResult? Run(PreviewData data, IReadOnlyList<(string Ticker, decimal Percent)> mix, decimal? volatilityTarget)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(mix);
        var parts = mix.Where(item => item.Percent > 0m).ToList();
        if (parts.Count == 0 || parts.Any(item => !data.Tickers.ContainsKey(item.Ticker)))
        {
            return null;
        }

        var returns = Thermostat.MixReturns(
        [
            .. parts.Select(item =>
            {
                var ticker = data.Tickers[item.Ticker];
                IReadOnlyDictionary<DateOnly, double> byDay = ticker.Days.Zip(ticker.Returns).ToDictionary(pair => DateOnly.FromDayNumber(pair.First), pair => pair.Second);
                return (byDay, item.Percent);
            }),
        ]);
        var rates = data.RiskFree.GroupBy(pair => (int)pair[0]).ToDictionary(group => DateOnly.FromDayNumber(group.Key), group => (decimal)group.Last()[1]);
        return Preview.Run(returns, volatilityTarget, data.Window, rates, DateOnly.FromDayNumber(data.From), StartingValue);
    }

    /// <summary>The days a history's figures run over, from its first close to its last: "December 7, 2021 – December 7, 2026".</summary>
    /// <param name="result">The history.</param>
    /// <returns>The period; null when there are no figures.</returns>
    public static string? Period(PreviewResult? result) =>
        result is { Problem: null, From: { } from, Through: { } through }
            ? $"{from.ToString("MMMM d, yyyy", English)} – {through.ToString("MMMM d, yyyy", English)}"
            : null;

    /// <summary>The card's five figures for a history (dashes where there is none), in the order and words of the Actual row.</summary>
    /// <param name="result">The history.</param>
    /// <returns>The figures.</returns>
    public static IReadOnlyList<CardFigure> Figures(PreviewResult? result)
    {
        var figures = result?.Problem is null ? result?.Figures : null;
        string Percent(decimal? value) => value is { } number ? number.ToString("P1", English) : "—";
        return
        [
            new CardFigure("Annual return", Percent(figures?.AnnualizedReturn)),
            new CardFigure("Volatility", Percent(figures?.Volatility)),
            new CardFigure("Sharpe ratio", figures?.SharpeRatio is { } sharpe ? sharpe.ToString("0.00", English) : "—"),
            new CardFigure("Worst drop", figures?.MaximumDrawdown is { } drop ? (drop == 0m ? "0%" : "−" + drop.ToString("P1", English)) : "—"),
            new CardFigure($"{Currencies.Format(StartingValue, Currencies.Dollar)} grew to", result?.Problem is null && result?.EndingValue is { } ending ? Currencies.Abbreviate(ending, Currencies.Dollar) : "—"),
        ];
    }
}
