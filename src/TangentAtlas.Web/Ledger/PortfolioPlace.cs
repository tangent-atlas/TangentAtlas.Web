// <copyright file="PortfolioPlace.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A place a new portfolio can go: the household (the first level), or a portfolio, with its depth in the tree.</summary>
public sealed record PortfolioPlace(Guid NodeId, string Name, int Depth);
