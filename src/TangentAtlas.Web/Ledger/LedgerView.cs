// <copyright file="LedgerView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>What the person sees of their tenants: a person may belong to several (their household, an adviser's firm).</summary>
/// <param name="TenantIds">Their tenants, as the ledger lists them.</param>
/// <param name="AsOf">The time of the latest price their values use; null while they have none.</param>
/// <param name="Accounts">Every tenant's accounts, tenant by tenant.</param>
/// <param name="Portfolios">Every tenant's first-level portfolios (the household itself is never shown), in the household's
/// order, tenant by tenant.</param>
/// <param name="Unfiled">Active accounts in no portfolio, so they don't disappear.</param>
/// <param name="Favorites">The members the signed-in person has starred, in their order: the dashboard's cards.</param>
/// <param name="Charts">The charts at the top level.</param>
/// <param name="Alerts">The household's errors and warnings, errors first.</param>
public sealed record LedgerView(
    IReadOnlyList<Guid> TenantIds,
    DateTimeOffset? AsOf,
    IReadOnlyList<AccountView> Accounts,
    IReadOnlyList<PortfolioView> Portfolios,
    IReadOnlyList<AccountView> Unfiled,
    IReadOnlyList<StarredView> Favorites,
    IReadOnlyList<ChartView>? Charts = null,
    IReadOnlyList<AlertView>? Alerts = null)
{
    /// <summary>Gets the household's errors, warnings and information the person hasn't cleared, in that order.</summary>
    public IReadOnlyList<AlertView> AllAlerts => [.. (this.Alerts ?? []).Where(alert => !alert.IsCleared)];

    /// <summary>Gets the ones the person cleared that are still true: listed on the compliance page only.</summary>
    public IReadOnlyList<AlertView> ClearedAlerts => [.. (this.Alerts ?? []).Where(alert => alert.IsCleared)];

    /// <summary>Gets the charts at the top level.</summary>
    public IReadOnlyList<ChartView> TopCharts => this.Charts ?? [];
}
