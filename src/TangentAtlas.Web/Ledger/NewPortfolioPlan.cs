// <copyright file="NewPortfolioPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A new portfolio, as the person sets it up (founder, December 2: just its basic attributes): its name, a description, its
/// base currency and its place in the tree.  It is created empty and manual: its accounts are added on its page (a Play Money account brings
/// its Play Money with it), and how it is managed is chosen there.
/// </summary>
/// <param name="TenantId">The tenant it is written to.</param>
/// <param name="Name">Its name.</param>
/// <param name="ParentId">The household (a portfolio at the first level) or a portfolio to put it in.</param>
/// <param name="Star">Whether to star it, so it shows on the person's dashboard.</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="BaseCurrency">What its figures are measured in and its model trades in: Play Money by default, for now.</param>
public sealed record NewPortfolioPlan(
    Guid TenantId,
    string Name,
    Guid ParentId,
    bool Star,
    string? Description = null,
    string BaseCurrency = Currencies.PlayMoney);
