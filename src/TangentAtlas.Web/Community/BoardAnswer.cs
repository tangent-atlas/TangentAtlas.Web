// <copyright file="BoardAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

/// <summary>A page of the leaderboard, as the ledger answers it (<c>v1/leaderboard</c>).</summary>
/// <param name="Date">The close it was measured at; null before the first.</param>
/// <param name="Count">How many entries there are on all its pages.</param>
/// <param name="Rows">This page's entries, best first.</param>
/// <param name="Yours">The person's own entry, whichever page it is on.</param>
public sealed record BoardAnswer(DateOnly? Date, int Count, IReadOnlyList<BoardRowAnswer> Rows, BoardRowAnswer? Yours);
