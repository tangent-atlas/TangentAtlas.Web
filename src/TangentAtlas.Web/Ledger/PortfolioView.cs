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
/// <param name="PrimaryChoices">The brokerage accounts beneath it a model can trade: the choices for its primary broker
/// (founder, December 2).</param>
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
    /// <summary>
    /// Gets its primary broker (founder, December 2): the brokerage account its model trades through, as the ledger decides
    /// it (<c>Rebalancing.PrimaryBrokerOf</c>).  The one chosen, when it is still one of the choices; otherwise the only
    /// choice; otherwise none, until the person chooses.
    /// </summary>
    public AccountView? PrimaryBroker => this.PrimaryChoices is not { Count: > 0 } choices
        ? null
        : choices.FirstOrDefault(choice => choice.AccountId == this.PrimaryAccountId) ?? (choices.Count == 1 ? choices[0] : null);

    /// <summary>Gets what a personal index here may hold as its reserve asset: what its trading broker offers; empty with none.</summary>
    public IReadOnlyList<ReserveChoice> ReserveChoices => this.PrimaryBroker?.Offers ?? [];

    /// <summary>
    /// Gets the currency its model trades in: its primary broker's (Play Money at the Play Money broker, dollars at a real
    /// one); its base currency when it has no primary broker.  The base currency is only what its figures are shown in.
    /// </summary>
    public string TradingCurrency => this.PrimaryBroker is { } broker ? TradingCurrencyOf(broker) : this.BaseCurrency;

    /// <summary>
    /// Gets the currencies its brokers deal in, its trading one first: everything a broker offers is listed in its settlement
    /// currency, so what can be added here is listed in one of these (founder, December 15: only what the brokers of its
    /// accounts offer).  Empty until it has a brokerage account.
    /// </summary>
    public IReadOnlyList<string> BrokerCurrencies =>
        [.. (this.PrimaryChoices ?? []).Select(TradingCurrencyOf).Distinct(StringComparer.Ordinal).OrderByDescending(currency => currency == this.TradingCurrency).ThenBy(currency => currency, StringComparer.Ordinal)];

    /// <summary>Gets the currencies it can be shown in, alphabetically.</summary>
    public IReadOnlyList<string> Choices => this.Views is null ? [this.Currency] : [.. this.Views.Keys.Append(this.Currency).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>The currency a brokerage account trades in: Play Money at the Play Money broker, dollars at a real one.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The currency.</returns>
    public static string TradingCurrencyOf(AccountView account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return account.IsPlayMoney ? Currencies.PlayMoney : Currencies.Dollar;
    }

    /// <summary>Why securities can't be added here: the first one none of its brokers offers; null when they all can be.</summary>
    /// <param name="choices">The securities.</param>
    /// <returns>The reason, in the person's words.</returns>
    public string? OfferProblem(IEnumerable<SecurityChoice> choices)
    {
        var offered = this.BrokerCurrencies;
        if (choices.FirstOrDefault(choice => !offered.Contains(choice.Currency)) is not { } unoffered)
        {
            return null;
        }

        return offered.Count == 0 ? $"{unoffered.Symbol} can't be added until this portfolio has a brokerage account." : $"{unoffered.Symbol} isn't offered by this portfolio's broker.";
    }

    /// <summary>
    /// The portfolio's figures in a currency: worth, holdings, statistics, paid in and days all converted.  Its structure
    /// (portfolios, accounts, model) is the same in every currency.
    /// </summary>
    public PortfolioView In(string? currency) => currency is null || currency == this.Currency ? this : this.Views?.GetValueOrDefault(currency) ?? this;
}
