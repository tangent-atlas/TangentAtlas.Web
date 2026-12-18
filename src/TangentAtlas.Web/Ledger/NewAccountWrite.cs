// <copyright file="NewAccountWrite.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// What the website writes for a new account: its rows in one batch, then what was put in (if anything).  A brokerage
/// account (<paramref name="AtBroker"/>) is first opened at the Play Money Brokerage, with nothing in it, and then given
/// that amount as its cash (founder, December 17); any other account is given it as its opening balance.
/// </summary>
/// <param name="AccountId">The account.</param>
/// <param name="Rows">Its rows.</param>
/// <param name="Balance">What was put in, with the request's key; null for nothing.</param>
/// <param name="AtBroker">Whether the account is held at the Play Money Brokerage.</param>
public sealed record NewAccountWrite(Guid AccountId, LedgerScript Rows, OpeningBalanceRequest? Balance, bool AtBroker = false);
