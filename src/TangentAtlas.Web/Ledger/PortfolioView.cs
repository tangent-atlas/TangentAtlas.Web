// <copyright file="PortfolioView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A portfolio: what it's worth now (its accounts' values, live), what it holds across them, its books (measured by the
/// ledger at each close), and what it contains, in the household's order.
/// </summary>
/// <param name="Holdings">Its accounts' holdings added up, asset by asset: the largest first, cash last.</param>
/// <param name="Performance">Its statistics; null until the ledger has measured it.</param>
/// <param name="NetFlows">What has come in less what has gone out, over its books.</param>
/// <param name="Portfolios">The portfolios in it.</param>
/// <param name="Accounts">The accounts in it directly (not in its portfolios).</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Days">Its books at each close.</param>
/// <param name="ModelName">The model that governs it: its own, or the nearest parent's; null when none does (tracked, not
/// managed).</param>
/// <param name="IsModelInherited">Whether that model is a parent's.</param>
/// <param name="Restricted">Its restricted list: its own and every parent's, by symbol.</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="Currency">The currency its figures are in: at first its base currency.  Every value is converted at the
/// latest published rate; a holding in a currency with a rate of zero (Play Money in dollars) counts zero.</param>
/// <param name="BaseCurrency">Its base currency, which the person chooses on its page.</param>
/// <param name="Views">The same portfolio's figures in each other currency the tenant has.</param>
/// <param name="PrimaryAccountId">Its primary brokerage account, if the person chose one.</param>
/// <param name="Model">The model that governs it, in full; null when none does.</param>
/// <param name="PrimaryChoices">The tradable accounts beneath it when more than one of them holds the same currency, so a
/// primary is needed (model-rules.md rule 4); empty when each currency is held by one, and the choice isn't shown.</param>
/// <param name="Restrictions">Its restricted list in full: each restriction, and the portfolio that set it.</param>
/// <param name="Charts">The charts in it.</param>
public sealed record PortfolioView(
    Guid PortfolioId,
    string Name,
    decimal? MarketValue,
    IReadOnlyList<HoldingView> Holdings,
    PerformanceView? Performance,
    decimal NetFlows,
    IReadOnlyList<PortfolioView> Portfolios,
    IReadOnlyList<AccountView> Accounts,
    bool IsFavorite,
    IReadOnlyList<DayView> Days,
    string? ModelName,
    bool IsModelInherited,
    IReadOnlyList<string> Restricted,
    string? Description = null,
    string Currency = Currencies.Dollar,
    string BaseCurrency = Currencies.Dollar,
    IReadOnlyDictionary<string, PortfolioView>? Views = null,
    Guid? PrimaryAccountId = null,
    IReadOnlyList<AccountView>? PrimaryChoices = null,
    ModelView? Model = null,
    IReadOnlyList<RestrictionView>? Restrictions = null,
    IReadOnlyList<ChartView>? Charts = null)
{
    /// <summary>Gets the currencies it can be shown in, alphabetically.</summary>
    public IReadOnlyList<string> Choices => this.Views is null ? [this.Currency] : [.. this.Views.Keys.Append(this.Currency).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>
    /// The portfolio's figures in a currency: worth, holdings, statistics, paid in and days all converted.  Its structure
    /// (portfolios, accounts, model) is the same in every currency.
    /// </summary>
    public PortfolioView In(string? currency) => currency is null || currency == this.Currency ? this : this.Views?.GetValueOrDefault(currency) ?? this;
}
