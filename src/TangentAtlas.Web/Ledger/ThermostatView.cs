// <copyright file="ThermostatView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A model's thermostat in one currency (the ledger's ModelThermostat): how much its stocks have been moving, and so the
/// share invested under its risk setting; or why it can't be measured yet.
/// </summary>
/// <param name="Volatility">Its stocks' recent volatility, annualized.</param>
/// <param name="InvestedShare">The share in stocks (the rest is the reserve asset); null while it can't be measured or reached.</param>
/// <param name="ReserveVolatility">The reserve asset's volatility over the same days (0 for cash).</param>
public sealed record ThermostatView(string Currency, decimal? InvestedShare, decimal? Volatility, DateOnly? Through, string? Reason, decimal? ReserveVolatility = null);
