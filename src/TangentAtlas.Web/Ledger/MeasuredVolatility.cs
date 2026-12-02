// <copyright file="MeasuredVolatility.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A portfolio's measured volatility, to set a new one's target from by hand.</summary>
public sealed record MeasuredVolatility(Guid PortfolioId, string Name, decimal Volatility);
