// <copyright file="WorkspaceGroup.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One asset class's tile: its lines, their value and their share of the portfolio.</summary>
public sealed record WorkspaceGroup(AssetClass Class, decimal? Value, decimal? Share, IReadOnlyList<WorkspaceLine> Lines);
