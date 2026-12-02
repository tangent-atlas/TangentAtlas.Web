// <copyright file="ModelLineView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One line of a model (<c>model-lines-design.md</c>): a security, or a currency's own line, and its weight.</summary>
/// <param name="AssetId">The security (or the currency's cash) it names.</param>
/// <param name="Fraction">Its weight, a fraction of what the portfolio holds in the security's currency; null for a line in
/// the model with no weight yet (held as it is, neither bought nor sold); for a currency's line, the cash it keeps at least.</param>
/// <param name="RowVersion">The weight row's version, for changing it.</param>
public sealed record ModelLineView(string Symbol, string SecurityCurrency, AssetClass Class, decimal? Fraction, Guid AssetId = default, long RowVersion = 0);
