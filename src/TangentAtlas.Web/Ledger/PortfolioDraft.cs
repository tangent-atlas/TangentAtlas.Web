// <copyright file="PortfolioDraft.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A portfolio page's uncommitted changes: the mode chosen, a personal index's companies and risk, the securities added,
/// the holdings removed, the weights typed, and what a personal index is ranked by.
/// </summary>
public sealed record PortfolioDraft(
    ManagedAs? Mode,
    int? Companies,
    decimal? Risk,
    IReadOnlyList<SecurityChoice> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyDictionary<string, decimal> Weights,
    string? IndexCode = null)
{
    /// <summary>Gets a value indicating whether nothing was changed.</summary>
    public bool IsEmpty => this.Mode is null && this.Companies is null && this.Risk is null && this.Added.Count == 0 && this.Removed.Count == 0 && this.Weights.Count == 0 && this.IndexCode is null;
}
