// <copyright file="HoldingsSegment.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One segment of a portfolio card's holdings bar.</summary>
/// <param name="Label">What it shows in bold: a ticker, "N more" or "Cash".</param>
/// <param name="Amount">Its value, short ("$110k").</param>
/// <param name="Width">Its share of the bar, in percent.</param>
/// <param name="CssClass">Its colour.</param>
/// <param name="Title">What hovering over it shows: each holding in it, in full.</param>
/// <param name="Parts">For "N more", each holding's share of the segment, in percent, largest first (one division each);
/// empty for any other segment.</param>
public sealed record HoldingsSegment(string Label, string Amount, decimal Width, string CssClass, string Title, IReadOnlyList<decimal> Parts);
