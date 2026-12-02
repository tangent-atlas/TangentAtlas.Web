// <copyright file="ChartLine.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>One member's line on a chart: the growth of $1,000,000 at each close, and its figures over the period.</summary>
/// <param name="Points">The value at each close, from the chart's start; none for a member with no measured close yet.</param>
/// <param name="Figures">Its figures over the same days.</param>
public sealed record ChartLine(Guid NodeId, string Name, IReadOnlyList<(DateOnly Date, decimal Value)> Points, PerformanceFigures? Figures);
