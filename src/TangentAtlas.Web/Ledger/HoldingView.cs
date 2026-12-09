// <copyright file="HoldingView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A holding, named and valued.</summary>
/// <param name="Name">What the page calls it: its ticker, or its currency's code ("USD").</param>
/// <param name="Symbol">Its ticker or currency code, which also names its picture.</param>
/// <param name="FullName">Its full name, when the ledger has one.</param>
/// <param name="Price">Its price, in its own currency (<paramref name="SecurityCurrency"/>).</param>
/// <param name="MarketValue">Its value in the currency the page is shown in, at the latest published rate: zero at a rate of
/// zero (Play Money in dollars), null without a price or a rate.</param>
/// <param name="SecurityCurrency">The security's currency: part of its name (PMD|SPY and USD|SPY are two lines).  A column
/// the page keeps hidden for now.</param>
/// <param name="Rate">The rate its value was converted at (1 in its own currency); null when there is none.</param>
/// <param name="Kind">Its asset class, from the ledger's kind of asset; when not given, cash or stocks.</param>
/// <param name="Accounts">The accounts it is held in, each with its part (a portfolio's holdings; founder, December 8:
/// the Account column and grouping); none on an account's own page.</param>
public sealed record HoldingView(string Name, string Symbol, string? FullName, decimal Quantity, decimal? Price, decimal? MarketValue, decimal? Weight, decimal? TargetWeight, bool IsCash, string SecurityCurrency = Currencies.Dollar, decimal? Rate = 1m, AssetClass? Kind = null, IReadOnlyList<HoldingShare>? Accounts = null)
{
    /// <summary>Gets its asset class: the dashboard's bar and the portfolio page's tiles group by it.</summary>
    public AssetClass Class => this.Kind ?? (this.IsCash ? AssetClass.Cash : AssetClass.Stocks);
}
