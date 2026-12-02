// <copyright file="ChartRates.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The risk-free rate the chart's Sharpe ratios are measured against.</summary>
public static class ChartRates
{
    /// <summary>
    /// Each day's risk-free return, from the ledger's market history (the same cache the five-year preview uses); empty
    /// when it can't be had, and the Sharpe ratios are dashes.
    /// </summary>
    public static async Task<IReadOnlyDictionary<DateOnly, double>> RiskFreeAsync(MarketReturns returns, LiveLedgerLease lease, LedgerView? view, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(returns);
        ArgumentNullException.ThrowIfNull(lease);
        if ((view?.TenantIds is { Count: > 0 } tenantIds ? tenantIds[0] : default(Guid?)) is not { } tenantId || tenantId == Guid.Empty)
        {
            return new Dictionary<DateOnly, double>();
        }

        try
        {
            var data = await returns.GetAsync((tickers, token) => lease.GetMarketHistoryAsync(tenantId, tickers, token), ["SPY"], cancellationToken);
            return data.RiskFree.GroupBy(pair => (int)pair[0]).ToDictionary(group => DateOnly.FromDayNumber(group.Key), group => group.Last()[1]);
        }
        catch (Exception exception) when (exception is LedgerUnavailableException or HttpRequestException or TaskCanceledException)
        {
            return new Dictionary<DateOnly, double>();
        }
    }
}
