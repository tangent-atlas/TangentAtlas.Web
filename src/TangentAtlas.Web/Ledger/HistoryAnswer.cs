// <copyright file="HistoryAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A Five Year History for a portfolio's card: its figures, the share it averaged in stocks, and the days it runs over.</summary>
/// <param name="Figures">The five figures (dashes where there is no history).</param>
/// <param name="Invested">The share invested on average (one is fully invested); null when there is no history.</param>
/// <param name="Period">The days it runs over, for the heading's hover; null when there is no history.</param>
public sealed record HistoryAnswer(IReadOnlyList<CardFigure> Figures, decimal? Invested, string? Period)
{
    /// <summary>Gets the answer when there is nothing to work it out from: the headings, with dashes.</summary>
    public static HistoryAnswer None { get; } = new(FiveYearHistory.Empty, null, null);
}
