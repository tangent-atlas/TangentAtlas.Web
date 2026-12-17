// <copyright file="CommittedHistory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// A portfolio's Five Year History as committed (founder, December 17: the dashboard's card shows the same Actual and Five
/// Year History as the portfolio's Summary): what its model's settings would have done over the last five years, worked out
/// by the same functions the portfolio's page uses (<see cref="FiveYearHistory"/>, <see cref="PersonalIndexHistory"/>).
/// The page works out the settings turned on it and not yet committed itself; with nothing turned, the two agree.
/// </summary>
public static class CommittedHistory
{
    /// <summary>
    /// What a portfolio's committed settings key on: two portfolios with the same key have the same history, so the
    /// dashboard works each out once.  Null when it has no history to work out (Manual, or a model with nothing in it).
    /// </summary>
    /// <param name="portfolio">The portfolio.</param>
    /// <returns>The key.</returns>
    public static string? KeyOf(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        return Management.Of(portfolio.Model) switch
        {
            ManagedAs.TargetWeights when Mix(portfolio) is { Count: > 0 } mix => "W|" + string.Join(',', mix.Select(item => $"{item.Ticker}:{item.Percent}")),
            ManagedAs.PersonalIndex when portfolio.Model?.Companies is > 0 => $"I|{IndexCode(portfolio)}|{portfolio.Model?.Companies}|{string.Join(',', Restricted(portfolio).Order(StringComparer.Ordinal))}|{RiskTarget(portfolio)}|{Reserve(portfolio)}",
            _ => null,
        };
    }

    /// <summary>Works out a portfolio's history from the ledger (through the cache of returns, which every page shares).</summary>
    /// <param name="portfolio">The portfolio.</param>
    /// <param name="returns">The cache of market returns.</param>
    /// <param name="history">Asks the ledger for the raw history of some tickers.</param>
    /// <param name="rankings">Asks the ledger for an index's kept rankings.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The history; <see cref="HistoryAnswer.None"/> when there is none to work out.</returns>
    public static async Task<HistoryAnswer> GetAsync(
        PortfolioView portfolio,
        MarketReturns returns,
        Func<IReadOnlyList<string>, CancellationToken, Task<MarketHistoryAnswer>> history,
        Func<string, CancellationToken, Task<MarketRankingsAnswer>> rankings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(returns);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(rankings);
        switch (Management.Of(portfolio.Model))
        {
            case ManagedAs.TargetWeights:
            {
                var mix = Mix(portfolio);
                if (mix.Count == 0)
                {
                    return HistoryAnswer.None;
                }

                var data = await returns.GetAsync(history, mix.Select(item => item.Ticker), cancellationToken);
                return Of(FiveYearHistory.Run(data, mix, null));   // fully invested: only a personal index has a volatility target
            }

            case ManagedAs.PersonalIndex when portfolio.Model?.Companies is int companies and > 0:
            {
                var kept = await rankings(IndexCode(portfolio), cancellationToken);
                var restricted = Restricted(portfolio);
                var reserve = Reserve(portfolio);
                var needed = PersonalIndexHistory.Tickers(kept.Rankings, companies, restricted, DateOnly.FromDateTime(DateTime.Today).AddYears(-MarketReturns.Years));
                if (reserve is not null && !needed.Contains(reserve, StringComparer.Ordinal))
                {
                    needed = [.. needed, reserve];
                }

                if (needed.Count == 0)
                {
                    return HistoryAnswer.None;
                }

                var data = await returns.GetAsync(history, needed, cancellationToken);
                return Of(PersonalIndexHistory.Run(kept.Rankings, data, companies, restricted, RiskTarget(portfolio), reserve));
            }

            default:
                return HistoryAnswer.None;
        }
    }

    /// <summary>The card's answer for a history worked out.</summary>
    /// <param name="result">The history.</param>
    /// <returns>Its figures, the share it averaged invested, and its days.</returns>
    public static HistoryAnswer Of(PreviewResult? result) =>
        new(FiveYearHistory.Figures(result), result is { Problem: null } ? result.AverageInvested : null, FiveYearHistory.Period(result));

    /// <summary>The model's weighted lines, cash and lines with no weight left out (as the portfolio's page has them, unturned).</summary>
    private static IReadOnlyList<(string Ticker, decimal Percent)> Mix(PortfolioView portfolio) =>
    [
        .. (portfolio.Model?.Lines ?? [])
            .Where(line => line.Class != AssetClass.Cash && line.Fraction is > 0m)
            .Select(line => (NewPortfolios.Normalize(line.Symbol), line.Fraction!.Value)),
    ];

    private static string IndexCode(PortfolioView portfolio) => portfolio.Model?.IndexCode ?? Management.IndexCode;

    private static IReadOnlySet<string> Restricted(PortfolioView portfolio) =>
        (portfolio.Restrictions ?? []).Where(restriction => restriction.Scheme == SymbolScheme.Ticker).Select(restriction => NewPortfolios.Normalize(restriction.Code)).ToHashSet(StringComparer.Ordinal);

    /// <summary>The reserve asset's ticker when it is a security that moves; null for its broker's cash.</summary>
    private static string? Reserve(PortfolioView portfolio) =>
        portfolio.Model?.Reserve is { IsCash: false } security ? NewPortfolios.Normalize(security.Symbol) : null;

    /// <summary>
    /// The volatility target as the portfolio page's dial reads the model: whole percents from 0% to 30% (none set reads as
    /// 0%), so the dashboard and the page show the same history.
    /// </summary>
    private static decimal RiskTarget(PortfolioView portfolio) =>
        portfolio.Model is { HasThermostat: true, VolatilityTarget: { } target }
            ? Math.Clamp(Math.Round(target * 100m, 0, MidpointRounding.AwayFromZero), 0m, 30m) / 100m
            : 0m;
}
