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
/// <param name="Status">Its status symbol: what its stored trades are doing (state-machine design §15); none when nothing is.</param>
/// <param name="FailedTrades">The stored trades in it that didn't fill, waiting to be cleared.</param>
/// <param name="Pending">Of <paramref name="Quantity"/>, what decided trades will still buy (positive) or sell (negative).</param>
/// <param name="Trades">Its trades not yet filled: stored (open, at the broker, failed) and planned for the next run.</param>
/// <remarks>Quantity and MarketValue are what is held plus what the day's decided trades will still buy or sell, both legs
/// (founder, December 9): a purchase adds to the stock's line and takes its cost from the cash line, so the lines still add up
/// to the account's value.  Before the day's run they are what is held.</remarks>
public sealed record HoldingView(string Name, string Symbol, string? FullName, decimal Quantity, decimal? Price, decimal? MarketValue, decimal? Weight, decimal? TargetWeight, bool IsCash, string SecurityCurrency = Currencies.Dollar, decimal? Rate = 1m, AssetClass? Kind = null, IReadOnlyList<HoldingShare>? Accounts = null, HoldingStatus? Status = null, IReadOnlyList<Guid>? FailedTrades = null, decimal Pending = 0m, IReadOnlyList<TradeView>? Trades = null)
{
    /// <summary>Gets its asset class: the dashboard's bar and the portfolio page's tiles group by it.</summary>
    public AssetClass Class => this.Kind ?? (this.IsCash ? AssetClass.Cash : AssetClass.Stocks);
}
