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
/// the day; the next market day's close brings a fresh copy (<see cref="IsDue"/>).  All of it stays on our server: the
/// browser gets only the figures.
/// </summary>
public sealed class MarketReturns(TimeProvider clock)
{
    /// <summary>The years a preview covers.</summary>
    public const int Years = 5;

    /// <summary>
    /// The ledger requests a load makes at once (each of up to 20 tickers).  Two: the ledger reads eight of a request's tickers
    /// at once, and the vendor's allowance a minute is shared with the prices the Brokerage reads.
    /// </summary>
    public const int ConcurrentRequests = 2;

    /// <summary>
    /// The longest a ticker's returns are kept before the ledger is asked again, closes or not (for the vendor's corrections).
    /// Until December 21 it was an hour, so a personal index's few hundred companies were all asked for again after any
    /// hour away, and its Five Year History could wait minutes for them.
    /// </summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);

    /// <summary>The shortest a ticker's returns are kept: once a newer close is due, the ledger is asked again after this.</summary>
    public static readonly TimeSpan RecheckAfter = TimeSpan.FromMinutes(15);

    /// <summary>The time of day, in New York, after which a market day's closes are looked for (the ledger's, and some room).</summary>
    public static readonly TimeOnly ClosesPublishedAfter = new(16, 45);

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, TickerReturns Returns)> tickers = new(StringComparer.OrdinalIgnoreCase);

    private readonly Lock gate = new();

    private (DateTimeOffset At, DateOnly From, DateOnly Through, double[][] Rates)? period;

    private int fetches;

    /// <summary>Gets how many times the ledger has been asked (for tests).</summary>
    public int Fetches => Volatile.Read(ref this.fetches);

    /// <summary>
    /// Whether what was fetched at a moment is due again: kept for the day (the next market day's close brings a fresh copy),
    /// and never longer than <see cref="KeepFor"/>.
    /// </summary>
    /// <param name="at">When it was fetched.</param>
    /// <param name="now">The time now.</param>
    /// <returns>True when the ledger should be asked again.</returns>
    public static bool IsDue(DateTimeOffset at, DateTimeOffset now) =>
        now - at >= KeepFor
        || (now - at >= RecheckAfter && MarketCalendar.LatestClosedDay(now, ClosesPublishedAfter) > MarketCalendar.LatestClosedDay(at, ClosesPublishedAfter));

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
    /// The preview data for some tickers: from the cache, and from the ledger (as the person) for what isn't in it.
    /// </summary>
    /// <param name="fetch">Asks the ledger for the raw history of some tickers.</param>
    /// <param name="wanted">The tickers.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="progress">Told how many of the tickers asked of the ledger have come, and of how many; null for none.</param>
    /// <returns>The preview data.</returns>
    public async Task<PreviewData> GetAsync(Func<IReadOnlyList<string>, CancellationToken, Task<MarketHistoryAnswer>> fetch, IEnumerable<string> wanted, CancellationToken cancellationToken, Action<int, int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(wanted);
        var now = clock.GetUtcNow();
        var names = wanted.Select(NewPortfolios.Normalize).Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var stale = names.Where(name => !this.tickers.TryGetValue(name, out var held) || IsDue(held.At, now)).ToList();
        var missing = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        (DateTimeOffset At, DateOnly From, DateOnly Through, double[][] Rates)? kept;
        lock (this.gate)
        {
            kept = this.period;
        }

        if (stale.Count > 0 || kept is not { } current || IsDue(current.At, now))
        {
            // The ledger takes up to 20 at a time; the period and the rate come with any answer.  A few at once: one at a
            // time, a personal index's few hundred companies could take minutes.
            var batches = stale.Count == 0 ? [names.Take(1).DefaultIfEmpty("SPY").ToArray()] : stale.Chunk(20).ToArray();
            var done = 0;
            progress?.Invoke(0, stale.Count);
            await Parallel.ForEachAsync(batches, new ParallelOptions { MaxDegreeOfParallelism = ConcurrentRequests, CancellationToken = cancellationToken }, async (batch, token) =>
            {
                var answer = await fetch(batch, token);
                Interlocked.Increment(ref this.fetches);
                foreach (var history in answer.Tickers)
                {
                    this.tickers[history.Ticker] = (now, Digest(history));
                }

                foreach (var (name, why) in answer.Missing)
                {
                    missing[name] = why;
                }

                var answerRates = answer.RiskFreeRates.Select(rate => new[] { (double)rate.Date.DayNumber, (double)rate.Rate }).ToArray();
                lock (this.gate)
                {
                    this.period = (now, answer.Through.AddYears(-Years), answer.Through, answerRates);
                }

                progress?.Invoke(Math.Min(Interlocked.Add(ref done, batch.Length), stale.Count), stale.Count);
            });
        }

        (DateTimeOffset At, DateOnly From, DateOnly Through, double[][] Rates) answered;
        lock (this.gate)
        {
            answered = this.period!.Value;
        }

        var (_, from, through, rates) = answered;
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

        return new PreviewData(from.DayNumber, through.DayNumber, Thermostat.DefaultWindow, rates, found, new Dictionary<string, string>(missing, StringComparer.Ordinal));
    }
}
