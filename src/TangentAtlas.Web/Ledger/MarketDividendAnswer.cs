// <copyright file="MarketDividendAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

public sealed record MarketDividendAnswer(DateOnly ExDate, decimal Amount);
