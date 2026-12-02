// <copyright file="NewAccountPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A new Play Money account, as the person sets it up.</summary>
/// <param name="PortfolioId">The portfolio it goes in, or the household for the top level.</param>
/// <param name="Kind">What kind of account.</param>
/// <param name="Name">Its name (up to 32 characters).</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="Amount">For a brokerage account, checking or savings, the Play Money in it; for a card or a loan, what is
/// owed.  In Play Money (PMD), zero or more.</param>
public sealed record NewAccountPlan(
    Guid TenantId,
    Guid PortfolioId,
    NewAccountKind Kind,
    string Name,
    string? Description,
    decimal Amount);
