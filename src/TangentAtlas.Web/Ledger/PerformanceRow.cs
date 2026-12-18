// <copyright file="PerformanceRow.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A row of a portfolio's performance table (PerformanceTable.razor): Actual, or Five Year History.</summary>
/// <param name="Title">Its name.</param>
/// <param name="Figures">Its five figures.</param>
/// <param name="Stocks">The stocks' share for its temperature bar, in whole percent; null shows no bar.</param>
/// <param name="Hover">Said on hover over its name (the days a history runs over); null for none.</param>
/// <param name="Changed">Whether its figures are of settings turned on the page and not yet committed.</param>
/// <param name="Live">Whether a screen reader hears its figures change (the history, as the dials turn).</param>
public sealed record PerformanceRow(string Title, IReadOnlyList<CardFigure> Figures, int? Stocks = null, string? Hover = null, bool Changed = false, bool Live = false);
