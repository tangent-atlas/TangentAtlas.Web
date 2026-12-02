// <copyright file="PersonalIndex.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A personal index from the ledger's rankings, by the Joe 10's rules (pre-registration §20) with the person's two
/// settings: the N largest companies, less the restricted ones, the next in the ranking taking a restricted one's place
/// (model-rules.md, rule 4); each weighted by its full market value; Constant Weight (traded back to those weights every
/// day). Path A: a published, mechanical rule applied to the person's own settings.
/// </summary>
public static class PersonalIndex
{
    /// <summary>The ranking in force on a day: the latest whose ranking day is on or before it.</summary>
    /// <param name="rankings">The rankings, any order.</param>
    /// <param name="day">The day.</param>
    /// <returns>The ranking, or null before the first.</returns>
    public static MarketRankingAnswer? LatestOn(IReadOnlyList<MarketRankingAnswer> rankings, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(rankings);
        return rankings.Where(ranking => ranking.RankingDay <= day).MaxBy(ranking => ranking.RankingDay);
    }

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
        var chosen = new List<RankedCompanyAnswer>();
        var passed = new List<RankedCompanyAnswer>();
        foreach (var company in ranking.Companies.OrderBy(company => company.Rank))
        {
            if (chosen.Count >= companies)
            {
                break;
            }

            (restricted.Contains(NewPortfolios.Normalize(company.Ticker)) ? passed : chosen).Add(company);
        }

        var value = values ?? (company => company.MarketValue);
        var total = chosen.Sum(value);
        return (total > 0m ? [.. chosen.Select(company => new IndexMember(company, value(company) / total))] : [], passed);
    }
}
