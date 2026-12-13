// <copyright file="PersonalIndex.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// A personal index from the ledger's rankings, by the Joe 10's rules (pre-registration §20) with the person's two
/// settings: the N largest companies, less the restricted ones, the next in the ranking taking a restricted one's place
/// (model-rules.md, rule 4); each weighted by its full market value at the rebalance; Constant Weight (traded back to those
/// weights every day). Path A: a published, mechanical rule applied to the person's own settings.  The rules themselves are
/// the shared library's (<see cref="IndexRankings"/>, <see cref="IndexWeights"/>), which the ledger trades by (founder,
/// December 11: the website and the ledger agree at all times).
/// </summary>
public static class PersonalIndex
{
    /// <summary>The ranking in force at a moment: the latest whose rebalance has closed, as the ledger trades it.</summary>
    /// <param name="rankings">The rankings, any order.</param>
    /// <param name="now">The moment.</param>
    /// <returns>The ranking, or null before the first has taken effect.</returns>
    public static MarketRankingAnswer? InForce(IReadOnlyList<MarketRankingAnswer> rankings, DateTimeOffset now) =>
        IndexRankings.InForce(rankings, ranking => ranking.RankingDay, now);

    /// <summary>
    /// The companies a ranking gives a personal index of a size: the first <paramref name="companies"/> not restricted, in
    /// rank order, weighted by market value; and the restricted ones passed over on the way (the gaps).
    /// </summary>
    /// <param name="ranking">The ranking.</param>
    /// <param name="companies">How many companies it holds.</param>
    /// <param name="restricted">The restricted tickers.</param>
    /// <param name="values">The values to weight by, when not the ranking's own (a ticker's value at the rebalance).</param>
    /// <returns>The members, from the largest, and the restricted companies passed over.</returns>
    public static (IReadOnlyList<IndexMember> Members, IReadOnlyList<RankedCompanyAnswer> PassedOver) Members(
        MarketRankingAnswer ranking,
        int companies,
        IReadOnlySet<string> restricted,
        Func<RankedCompanyAnswer, decimal>? values = null)
    {
        ArgumentNullException.ThrowIfNull(ranking);
        ArgumentNullException.ThrowIfNull(restricted);
        var (chosen, passed) = IndexWeights.Choose(ranking.Companies.OrderBy(company => company.Rank), companies, company => restricted.Contains(NewPortfolios.Normalize(company.Ticker)));
        var weighed = IndexWeights.Weigh(chosen, values ?? (company => company.MarketValue));
        return ([.. weighed.Select(pair => new IndexMember(pair.Member, pair.Weight))], passed);
    }

    /// <summary>
    /// Each company's value at its ranking's rebalance (<see cref="IndexRankings.RebalanceValue"/>), from the daily total
    /// returns loaded so far; a company whose returns aren't loaded keeps its ranking value, as the ledger does.
    /// </summary>
    /// <param name="ranking">The ranking.</param>
    /// <param name="data">The returns loaded, if any.</param>
    /// <returns>The value of each of its companies.</returns>
    public static Func<RankedCompanyAnswer, decimal> RebalanceValues(MarketRankingAnswer ranking, PreviewData? data)
    {
        ArgumentNullException.ThrowIfNull(ranking);
        var byTicker = new Dictionary<string, IReadOnlyDictionary<DateOnly, double>>(StringComparer.Ordinal);
        return company =>
        {
            var ticker = NewPortfolios.Normalize(company.Ticker);
            if (!byTicker.TryGetValue(ticker, out var returns))
            {
                returns = data is not null && data.Tickers.TryGetValue(ticker, out var history)
                    ? history.Days.Zip(history.Returns).ToDictionary(day => DateOnly.FromDayNumber(day.First), day => day.Second)
                    : new Dictionary<DateOnly, double>();
                byTicker[ticker] = returns;
            }

            return IndexRankings.RebalanceValue(company.MarketValue, returns, ranking.TradingDay, ranking.RankingDay);
        };
    }
}
