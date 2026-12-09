// <copyright file="AccountView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One account: where it is held, what it holds, what it's worth, how it has done.</summary>
/// <param name="Type">The ledger's kind of account: Brokerage, RetirementPlan, Deposit, CreditCard or Loan.</param>
/// <param name="Institution">Where it is held.</param>
/// <param name="Number">Its number there, shortened to its last four characters.</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="IsPlayMoney">Whether it is a Play Money account (at the simulated broker): the person may enter its holdings by
/// hand.</param>
/// <param name="Currency">The currency its figures are shown in: at first <paramref name="HomeCurrency"/>.</param>
/// <param name="HomeCurrency">The base currency of the portfolio it sits in, which it opens in.  An account has no currency
/// of its own (model-rules.md): it holds securities and cash, each in its own currency.</param>
/// <param name="IsTradable">Whether a model can trade it: a brokerage account that isn't read-only.</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Views">The same account's figures in each other currency the tenant has.</param>
/// <param name="Offers">What its broker offers a personal index as a reserve asset (its cash first, then its listings);
/// empty for an account a model can't trade.</param>
public sealed record AccountView(
    Guid AccountId,
    string Name,
    string Type,
    string Institution,
    string? Number,
    decimal? MarketValue,
    decimal Cash,
    decimal NetContributions,
    decimal? Gain,
    string? ModelName,
    IReadOnlyList<HoldingView> Holdings,
    PerformanceView? Performance,
    IReadOnlyList<DayView> Days,
    string? Description = null,
    bool IsPlayMoney = false,
    string Currency = Currencies.Dollar,
    string HomeCurrency = Currencies.Dollar,
    IReadOnlyDictionary<string, AccountView>? Views = null,
    bool IsTradable = false,
    bool IsFavorite = false,
    IReadOnlyList<ReserveChoice>? Offers = null)
{
    /// <summary>Gets the currencies it can be shown in, its own first.</summary>
    public IReadOnlyList<string> Choices => this.Views is null ? [this.Currency] : [this.HomeCurrency, .. this.Views.Keys.Where(key => key != this.HomeCurrency).Order(StringComparer.Ordinal)];

    /// <summary>Its figures in a currency, or as they are when that currency isn't one the tenant has.</summary>
    public AccountView In(string? currency) => currency is null || currency == this.Currency ? this : this.Views?.GetValueOrDefault(currency) ?? this;
}
