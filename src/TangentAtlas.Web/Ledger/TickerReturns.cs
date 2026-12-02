// <copyright file="TickerReturns.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One ticker's daily total returns: the day (its day number) and the return, oldest first.</summary>
public sealed record TickerReturns(int[] Days, double[] Returns);
