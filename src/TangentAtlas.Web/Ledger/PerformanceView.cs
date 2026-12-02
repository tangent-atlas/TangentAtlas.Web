// <copyright file="PerformanceView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>An account's performance, as the ledger measures it from its daily returns.</summary>
public sealed record PerformanceView(
    DateOnly? From,
    DateOnly? Through,
    int Returns,
    decimal? TotalReturn,
    decimal? AnnualizedReturn,
    decimal? Volatility,
    decimal? SharpeRatio,
    decimal? MaximumDrawdown,
    bool IsRanked);
