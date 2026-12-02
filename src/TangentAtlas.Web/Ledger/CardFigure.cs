// <copyright file="CardFigure.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One figure in a portfolio card's row: a label and its value.</summary>
public sealed record CardFigure(string Label, string Value);
