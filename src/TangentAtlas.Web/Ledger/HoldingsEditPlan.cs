// <copyright file="HoldingsEditPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// The holdings a person wants a Play Money account to have: every holding they want (one left out is removed), and its
/// cash.
/// </summary>
public sealed record HoldingsEditPlan(Guid TenantId, Guid AccountId, IReadOnlyList<HoldingTarget> Holdings, decimal Cash);
