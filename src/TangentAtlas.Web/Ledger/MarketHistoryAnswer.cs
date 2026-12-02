// <copyright file="MarketHistoryAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The ledger's market history, as it answers (raw: closes, dividends and splits).</summary>
public sealed record MarketHistoryAnswer(DateOnly From, DateOnly Through, IReadOnlyList<MarketTickerAnswer> Tickers, IReadOnlyList<MarketRateAnswer> RiskFreeRates, Dictionary<string, string> Missing);
