// <copyright file="PreviewData.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// What the browser needs to work out a preview: each ticker's daily total returns, the daily risk-free rate as [day, rate]
/// pairs, the period (from, through, as day numbers), the thermostat's window, and the tickers that couldn't be had.  No
/// prices: those stay on our servers.
/// </summary>
public sealed record PreviewData(int From, int Through, int Window, double[][] RiskFree, Dictionary<string, TickerReturns> Tickers, Dictionary<string, string> Missing);
