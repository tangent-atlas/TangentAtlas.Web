// <copyright file="MarketRankingAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>One ranking: its day, the day whose closes it used, and its companies from the largest.</summary>
/// <param name="RankingDay">The ranking day (the second Friday of March, June, September or December).</param>
/// <param name="TradingDay">The day whose closes it used.</param>
/// <param name="Companies">Its companies.</param>
public sealed record MarketRankingAnswer(DateOnly RankingDay, DateOnly TradingDay, IReadOnlyList<RankedCompanyAnswer> Companies)
{
    /// <summary>Gets the day its weights are set at the close of, and traded to: the third Friday, a week after the ranking.</summary>
    public DateOnly RebalanceDay => IndexRankings.RebalanceDayOf(this.RankingDay);
}
