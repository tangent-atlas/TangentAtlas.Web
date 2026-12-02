// <copyright file="MarketRateAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

public sealed record MarketRateAnswer(DateOnly Date, decimal Rate);
