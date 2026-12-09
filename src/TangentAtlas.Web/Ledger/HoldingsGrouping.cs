// <copyright file="HoldingsGrouping.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A way the Holdings card can group its holdings: one of ours, or a third party's classification scheme.</summary>
/// <param name="Key">Its key on the page.</param>
/// <param name="Label">What the Group by menu calls it.</param>
/// <param name="Source">Whose scheme it is ("GICS · EODHD"); null for ours.</param>
/// <param name="IsAvailable">Whether its classifications are loaded, so it can be chosen.</param>
public sealed record HoldingsGrouping(string Key, string Label, string? Source, bool IsAvailable);
