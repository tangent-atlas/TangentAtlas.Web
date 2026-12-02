// <copyright file="NewHolding.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>One holding of a new portfolio: a ticker and its percent of what is invested.</summary>
/// <param name="Ticker">The ticker, as the market feed and the market history know it (SPY, AAPL).</param>
/// <param name="Percent">Its share of what is invested, in percent (60 for 60%).</param>
/// <param name="Kind">What it is, for a ticker the ledger doesn't know yet: a fund or a company's stock.</param>
public sealed record NewHolding(string Ticker, decimal Percent, AssetType Kind = AssetType.Equity);
