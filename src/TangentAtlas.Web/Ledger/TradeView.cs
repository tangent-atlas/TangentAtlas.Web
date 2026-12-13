// <copyright file="TradeView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// A trade in a holding not yet filled (the holding page, founder, December 11): a stored allocation, decided at a run, or one
/// the rules hold for the next run.
/// </summary>
/// <param name="AccountId">The account it trades in.</param>
/// <param name="Side">Buy or sell.</param>
/// <param name="Quantity">The shares it trades.</param>
/// <param name="Filled">The shares filled so far.</param>
/// <param name="Price">The price it was decided at; null for a planned one, which trades at the price then.</param>
/// <param name="TradingDay">The day it was decided for; null for a planned one.</param>
/// <param name="Status">Where a stored one stands; null for a planned one.</param>
/// <param name="TradeAllocationId">The stored allocation; null for a planned one.</param>
public sealed record TradeView(Guid AccountId, OrderSide Side, decimal Quantity, decimal Filled, decimal? Price, DateOnly? TradingDay, TradeAllocationStatus? Status, Guid? TradeAllocationId);
