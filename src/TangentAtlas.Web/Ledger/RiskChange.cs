// <copyright file="RiskChange.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A personal index's volatility dial turned on the page: its new target.</summary>
/// <param name="VolatilityTarget">The target, as a fraction a year (0.15 for 15%; 0 holds everything in the reserve asset).  Null
/// is taken as 0.</param>
public sealed record RiskChange(decimal? VolatilityTarget);
