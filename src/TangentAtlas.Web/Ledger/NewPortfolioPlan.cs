// <copyright file="NewPortfolioPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A new portfolio, as the person sets it up: what it holds (chosen holdings by percent: fixed weights, rebalanced), how
/// much is invested (fully, or under a volatility target, the thermostat), its name and place in the tree, and the Play
/// Money it starts with.
/// </summary>
/// <param name="VolatilityTarget">The volatility to hold, a year (0.15 for 15%); null to stay fully invested.</param>
/// <param name="ParentId">The household (a portfolio at the first level) or a portfolio to put it in.</param>
/// <param name="StartingCash">The Play Money (PMD) deposited into its account.</param>
/// <param name="Star">Whether to star it, so it shows on the person's dashboard.</param>
/// <param name="Description">An optional note shown under its name.</param>
public sealed record NewPortfolioPlan(
    Guid TenantId,
    string Name,
    Guid ParentId,
    IReadOnlyList<NewHolding> Holdings,
    decimal? VolatilityTarget,
    decimal StartingCash,
    bool Star,
    string? Description = null);
