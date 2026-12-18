// <copyright file="ManagementPlan.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// What the person chose in "Managed as": the mode, for a personal index how many companies, and the risk dial when it was
/// turned (null: as it is).
/// </summary>
/// <param name="Mode">The mode.</param>
/// <param name="Companies">A personal index's companies.</param>
/// <param name="Risk">A personal index's new volatility target; null to keep it (a new one starts at 0%).</param>
/// <param name="IndexCode">What a personal index is ranked by ("Ranked by", founder, December 15); null to keep it (a new one is ranked by market value).</param>
public sealed record ManagementPlan(ManagedAs Mode, int? Companies = null, RiskChange? Risk = null, string? IndexCode = null);
