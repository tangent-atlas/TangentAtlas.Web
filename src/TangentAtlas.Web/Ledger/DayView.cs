// <copyright file="DayView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>An account at one close.</summary>
public sealed record DayView(DateOnly Date, decimal? Value, decimal Flow, decimal? Return);
