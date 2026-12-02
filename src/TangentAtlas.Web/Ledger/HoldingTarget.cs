// <copyright file="HoldingTarget.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>One holding as the person wants it: a ticker and its shares (zero removes it).</summary>
/// <param name="Kind">What it is, for a ticker the household doesn't know yet: a fund or a company's stock.</param>
public sealed record HoldingTarget(string Ticker, decimal Quantity, AssetType Kind = AssetType.Equity);
