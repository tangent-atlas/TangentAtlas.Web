// <copyright file="MarketSplitAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

public sealed record MarketSplitAnswer(DateOnly Date, decimal Ratio);
