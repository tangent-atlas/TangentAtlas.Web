// <copyright file="RiskChange.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The risk dial turned on the page: a new volatility target, or none (fully invested).</summary>
/// <param name="VolatilityTarget">The target, as a fraction a year (0.15 for 15%); null for fully invested.</param>
public sealed record RiskChange(decimal? VolatilityTarget);
