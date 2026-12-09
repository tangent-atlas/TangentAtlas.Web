// <copyright file="HoldingsSection.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One group of the Holdings card: an asset class, a scheme's classification, or every holding (flat).</summary>
/// <param name="Key">Its key on the page.</param>
/// <param name="Label">Its heading.</param>
/// <param name="Class">The asset class it is, when grouped by asset class.</param>
/// <param name="Value">Its value in the portfolio's currency; null while a price is missing.</param>
/// <param name="Share">Its share of the portfolio.</param>
/// <param name="Lines">Its holdings, in the order chosen.</param>
public sealed record HoldingsSection(string Key, string Label, AssetClass? Class, decimal? Value, decimal? Share, IReadOnlyList<WorkspaceLine> Lines);
