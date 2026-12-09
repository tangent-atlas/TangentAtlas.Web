// <copyright file="PersonalIndexHistory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// What a personal index's settings would have done over the last five years (the card's Five Year History): at each
/// quarter's rebalance (the close of the third Friday) the members of that quarter's ranking, as they were ranked then
/// (never today's companies looked back), weighted by full market value at that close; traded back to those weights every
/// day until the next; then the thermostat, by the shared function the ledger trades by.  A member with no return on a day
/// (not yet listed, or gone) leaves its weight to the others that day.
/// </summary>
public static class PersonalIndexHistory
{
    /// <summary>The tickers whose returns the history needs: every member of every quarter it covers.</summary>
    /// <param name="rankings">The rankings.</param>
    /// <param name="companies">How many companies.</param>
    /// <param name="restricted">The restricted tickers.</param>
    /// <param name="from">The first day of the five years.</param>
    /// <returns>The tickers.</returns>
    public static IReadOnlyList<string> Tickers(IReadOnlyList<MarketRankingAnswer> rankings, int companies, IReadOnlySet<string> restricted, DateOnly from)
    {
        ArgumentNullException.ThrowIfNull(rankings);
        return [.. Quarters(rankings, from).SelectMany(ranking => PersonalIndex.Members(ranking, companies, restricted).Members).Select(member => NewPortfolios.Normalize(member.Company.Ticker)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The index's daily returns before the thermostat, from the rebalance before the five years begin.</summary>
    /// <param name="rankings">The rankings.</param>
    /// <param name="data">The members' daily total returns and the period.</param>
    /// <param name="companies">How many companies.</param>
    /// <param name="restricted">The restricted tickers.</param>
    /// <returns>The returns, oldest first; null when the rankings don't reach back to the five years' start.</returns>
    public static IReadOnlyList<(DateOnly Date, double Return)>? Returns(IReadOnlyList<MarketRankingAnswer> rankings, PreviewData data, int companies, IReadOnlySet<string> restricted)
    {
        ArgumentNullException.ThrowIfNull(rankings);
        ArgumentNullException.ThrowIfNull(data);
        var from = DateOnly.FromDayNumber(data.From);
        var quarters = Quarters(rankings, from);
        if (companies <= 0 || quarters.Count == 0 || quarters[0].RebalanceDay > from)
        {
            return null;
        }

        var byTicker = data.Tickers.ToDictionary(pair => pair.Key, pair => pair.Value.Days.Zip(pair.Value.Returns).ToDictionary(day => day.First, day => day.Second), StringComparer.Ordinal);
        var mix = new List<(DateOnly, double)>();
        for (var index = 0; index < quarters.Count; index++)
        {
            var quarter = quarters[index];
            var start = quarter.RebalanceDay.DayNumber;
            var end = index + 1 < quarters.Count ? quarters[index + 1].RebalanceDay.DayNumber : data.Through;

            // Weighted by full market value at the rebalance's close: the ranking day's value grown by the week's returns.
            var (members, _) = PersonalIndex.Members(quarter, companies, restricted, company => company.MarketValue * Growth(byTicker, company.Ticker, quarter.TradingDay.DayNumber, start));
            var held = members.Select(member => (Returns: byTicker.GetValueOrDefault(NewPortfolios.Normalize(member.Company.Ticker)), Weight: (double)member.Weight)).Where(member => member.Returns is not null).ToList();
            var days = held.SelectMany(member => member.Returns!.Keys).Where(day => day > start && day <= end).Distinct().Order();
            foreach (var day in days)
            {
                double sum = 0, weight = 0;
                foreach (var (returns, share) in held)
                {
                    if (returns!.TryGetValue(day, out var value))
                    {
                        sum += share * value;
                        weight += share;
                    }
                }

                if (weight > 0)
                {
                    mix.Add((DateOnly.FromDayNumber(day), sum / weight));
                }
            }
        }

        return mix;
    }

    /// <summary>The history: the index's returns through the thermostat at a target (null: fully invested).</summary>
    /// <param name="rankings">The rankings.</param>
    /// <param name="data">The members' daily total returns and the period.</param>
    /// <param name="companies">How many companies.</param>
    /// <param name="restricted">The restricted tickers.</param>
    /// <param name="volatilityTarget">The thermostat's target.</param>
    /// <param name="reserveTicker">The reserve asset's ticker when it is a security that moves (its returns in the data); null
    /// for cash, which earns nothing, as Play Money's does.  With one, the thermostat blends the two as the ledger trades, and
    /// a target no blend can reach has no history (dashes).</param>
    /// <returns>The history; null when it can't be worked out (no companies, or rankings that don't reach back).</returns>
    public static PreviewResult? Run(IReadOnlyList<MarketRankingAnswer> rankings, PreviewData data, int companies, IReadOnlySet<string> restricted, decimal? volatilityTarget, string? reserveTicker = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Returns(rankings, data, companies, restricted) is not { Count: > 0 } returns)
        {
            return null;
        }

        var rates = data.RiskFree.GroupBy(pair => (int)pair[0]).ToDictionary(group => DateOnly.FromDayNumber(group.Key), group => (decimal)group.Last()[1]);
        if (reserveTicker is null)
        {
            return Preview.Run(returns, volatilityTarget, data.Window, rates, DateOnly.FromDayNumber(data.From), FiveYearHistory.StartingValue);
        }

        // The reserve's returns: none loaded yet means none to show yet.
        if (!data.Tickers.TryGetValue(reserveTicker, out var reserve))
        {
            return null;
        }

        var reserveReturns = reserve.Days.Zip(reserve.Returns).ToDictionary(day => DateOnly.FromDayNumber(day.First), day => day.Second);
        return Preview.Run(returns, volatilityTarget, data.Window, rates, DateOnly.FromDayNumber(data.From), FiveYearHistory.StartingValue, reserveReturns, reserveTicker);
    }

    /// <summary>
    /// The rankings in force during the five years, oldest first: from the last one rebalanced at least six weeks before
    /// they begin (so the thermostat has its 21 days), or the last before they begin.
    /// </summary>
    private static List<MarketRankingAnswer> Quarters(IReadOnlyList<MarketRankingAnswer> rankings, DateOnly from)
    {
        var ordered = rankings.OrderBy(ranking => ranking.RankingDay).ToList();
        var first = ordered.FindLastIndex(ranking => ranking.RebalanceDay <= from.AddDays(-42));
        if (first < 0)
        {
            first = ordered.FindLastIndex(ranking => ranking.RebalanceDay <= from);
        }

        return first < 0 ? ordered : ordered.GetRange(first, ordered.Count - first);
    }

    private static decimal Growth(Dictionary<string, Dictionary<int, double>> byTicker, string ticker, int after, int through)
    {
        if (!byTicker.TryGetValue(NewPortfolios.Normalize(ticker), out var returns))
        {
            return 1m;
        }

        var growth = 1.0;
        foreach (var (day, value) in returns)
        {
            if (day > after && day <= through)
            {
                growth *= 1 + value;
            }
        }

        return (decimal)growth;
    }
}
