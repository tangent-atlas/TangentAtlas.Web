// <copyright file="StarredView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A member the person has starred: a card on their dashboard.  Exactly one of the three is set.</summary>
public sealed record StarredView(Guid NodeId, string Name, PortfolioView? Portfolio = null, AccountView? Account = null, ChartView? Chart = null);
