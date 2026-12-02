// <copyright file="NewChartPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A new chart, as the person describes it.  It goes where "+ New" was chosen and starts unstarred (founder,
/// November 28: "Items are always added at the level in the hierarchy where the option appears. Items are always
/// unstarred until the user stars them.").</summary>
/// <param name="ParentId">Where "+ New" was chosen: the household (the top level) or a portfolio.</param>
/// <param name="MemberIds">What it compares, in order: portfolios at that same level.</param>
public sealed record NewChartPlan(Guid TenantId, string Name, string? Description, Guid ParentId, IReadOnlyList<Guid> MemberIds);
