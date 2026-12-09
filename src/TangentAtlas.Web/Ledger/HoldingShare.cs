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
public sealed record HoldingShare(Guid AccountId, string AccountName, decimal Quantity, decimal? Value);
