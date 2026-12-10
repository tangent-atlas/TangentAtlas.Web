// <copyright file="MarketReturns.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Collections.Concurrent;
using AtlasLedger.Model;

/// <summary>
/// The heavy part of the five-year preview, done on our server once per ticker and shared by everyone: the ledger's closes,
/// dividends and splits turned into daily total returns by the shared function (<see cref="TickerHistory.TotalReturns"/>,
/// the one the ledger's thermostat uses), with the closes, dividends and splits the history holds whole shares by.  Kept for
/// the day; the next market day's close brings a fresh copy.  All of it stays on our server: the browser gets only the
/// figures.
/// </summary>
public sealed class MarketReturns(TimeProvider clock)
{
    /// <summary>The years a preview covers.</summary>
    public const int Years = 5;

    /// <summary>How long a ticker's returns are kept before the ledger is asked again.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, TickerReturns Returns)> tickers = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, MarketCloseAnswer> lastCloses = new(StringComparer.OrdinalIgnoreCase);
    private (DateTimeOffset At, DateOnly From, DateOnly Through, double[][] Rates)? period;

    /// <summary>Gets how many times the ledger has been asked (for tests).</summary>
    public int Fetches { get; private set; }

    /// <summary>The heavy part: closes, dividends and splits into daily bars (total returns by the shared function).</summary>
    /// <param name="history">The ledger's history of one ticker.</param>
    /// <returns>Its market days.</returns>
    public static TickerReturns Digest(MarketTickerAnswer history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var bars = DailyBar.Of(new TickerHistory(
                history.Ticker,
                history.Closes.ToDictionary(close => close.Date, close => close.Close),
                history.Dividends.GroupBy(dividend => dividend.ExDate).ToDictionary(group => group.Key, group => group.Sum(dividend => dividend.Amount)),
                history.Splits.GroupBy(split => split.Date).ToDictionary(group => group.Key, group => group.Aggregate(1m, (product, split) => product * split.Ratio))))
            .OrderBy(pair => pair.Key)
            .ToArray();
        return new TickerReturns(
            [.. bars.Select(pair => pair.Key.DayNumber)],
            [.. bars.Select(pair => pair.Value.Return)],
            [.. bars.Select(pair => pair.Value.Close)],
            [.. bars.Select(pair => pair.Value.Dividend)],
            [.. bars.Select(pair => pair.Value.Split)]);
    }

    /// <summary>
    /// A ticker's last close in the market history loaded so far (EODHD's, last night's): its last price until there is a
    /// live feed (founder, December 2).  Null when its history hasn't been loaded.
    /// </summary>
    /// <param name="ticker">The ticker.</param>
    /// <returns>Its last close and its day, or null.</returns>
    public MarketCloseAnswer? LastClose(string ticker) =>
        this.lastCloses.TryGetValue(NewPortfolios.Normalize(ticker), out var close) ? close : null;

    /// <summary>
    /// The preview data for some tickers: from the cache, and from the ledger (as the person) for what isn't in it.
    /// </summary>
    /// <param name="fetch">Asks the ledger for the raw history of some tickers.</param>
    /// <param name="wanted">The tickers.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<PreviewData> GetAsync(Func<IReadOnlyList<string>, CancellationToken, Task<MarketHistoryAnswer>> fetch, IEnumerable<string> wanted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(wanted);
        var now = clock.GetUtcNow();
        var names = wanted.Select(NewPortfolios.Normalize).Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var stale = names.Where(name => !this.tickers.TryGetValue(name, out var held) || now - held.At >= KeepFor).ToList();
        var missing = new Dictionary<string, string>(StringComparer.Ordinal);
        if (stale.Count > 0 || this.period is not { } current || now - current.At >= KeepFor)
        {
            // The ledger takes up to 20 at a time; the period and the rate come with any answer.
            var batches = stale.Count == 0 ? [[]] : stale.Chunk(20).ToArray();
            foreach (var batch in batches)
            {
                var answer = await fetch(batch.Length == 0 ? names.Take(1).DefaultIfEmpty("SPY").ToArray() : batch, cancellationToken);
                this.Fetches++;
                foreach (var history in answer.Tickers)
                {
                    this.tickers[history.Ticker] = (now, Digest(history));
                    if (history.Closes.Count > 0)
                    {
                        this.lastCloses[history.Ticker] = history.Closes.MaxBy(close => close.Date)!;
                    }
                }

                foreach (var (name, why) in answer.Missing)
                {
                    missing[name] = why;
                }

                this.period = (now, answer.Through.AddYears(-Years), answer.Through, answer.RiskFreeRates.Select(rate => new[] { (double)rate.Date.DayNumber, (double)rate.Rate }).ToArray());
            }
        }

        var (_, from, through, rates) = this.period!.Value;
        var found = new Dictionary<string, TickerReturns>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (this.tickers.TryGetValue(name, out var held))
            {
                found[name] = held.Returns;
            }
            else
            {
                missing.TryAdd(name, "No history for it.");
            }
        }

        return new PreviewData(from.DayNumber, through.DayNumber, Thermostat.DefaultWindow, rates, found, missing);
    }
}
