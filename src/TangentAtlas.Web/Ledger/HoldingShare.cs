// <copyright file="HoldingShare.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One account's part of a portfolio's holding: where it is held, how much, and what it is worth.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="AccountName">The account's name, as the page shows it ("Brokerage ••0110").</param>
/// <param name="Quantity">How much of it the account holds.</param>
/// <param name="Value">Its value in the page's currency; null without a price or a rate.</param>
/// <param name="Pending">Of <paramref name="Quantity"/>, what decided trades will still buy (positive) or sell (negative): the
/// holding page's "to come" (founder, December 11).</param>
public sealed record HoldingShare(Guid AccountId, string AccountName, decimal Quantity, decimal? Value, decimal Pending = 0m);
