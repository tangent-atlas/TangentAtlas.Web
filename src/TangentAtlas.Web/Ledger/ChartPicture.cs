// <copyright file="ChartPicture.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A chart, drawn: each member's line from the same start, the later of its members' first closes.</summary>
/// <param name="From">The start: the close every line starts at $1,000,000 from; with nothing measured, the period's start.</param>
/// <param name="Through">The last close any member has; with nothing measured, today.</param>
public sealed record ChartPicture(DateOnly? From, DateOnly Through, IReadOnlyList<ChartLine> Lines)
{
    /// <summary>Gets a value indicating whether whether any line has something to draw.</summary>
    public bool HasData => this.Lines.Any(line => line.Points.Count > 1);
}
