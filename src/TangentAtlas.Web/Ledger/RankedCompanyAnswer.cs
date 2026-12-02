// <copyright file="RankedCompanyAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A company's place in a ranking.</summary>
/// <param name="Rank">Its place, from 1.</param>
/// <param name="Ticker">The listing it is held through ("BRK-B").</param>
/// <param name="Name">The company's name.</param>
/// <param name="Exchange">The listing's exchange.</param>
/// <param name="MarketValue">The company's full market value on the ranking day.</param>
public sealed record RankedCompanyAnswer(int Rank, string Ticker, string Name, string Exchange, decimal MarketValue);
