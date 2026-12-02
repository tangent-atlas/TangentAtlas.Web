// <copyright file="MarketTickerAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

public sealed record MarketTickerAnswer(string Ticker, IReadOnlyList<MarketCloseAnswer> Closes, IReadOnlyList<MarketDividendAnswer> Dividends, IReadOnlyList<MarketSplitAnswer> Splits);
