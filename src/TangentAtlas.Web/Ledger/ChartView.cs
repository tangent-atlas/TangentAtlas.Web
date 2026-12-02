// <copyright file="ChartView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// A chart (founder, November 28): a node of its own in the household's tree, added and deleted like a portfolio, holding
/// no money.  What it shows is only what the person put in it: its members, portfolios or accounts anywhere in the household.
/// </summary>
/// <param name="MemberIds">Its members, in their order: portfolios at its own level.</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Period">The window it shows, remembered on the chart.</param>
public sealed record ChartView(Guid ChartId, string Name, IReadOnlyList<Guid> MemberIds, bool IsFavorite, string? Description = null, ChartPeriod Period = ChartPeriod.OneYear);
