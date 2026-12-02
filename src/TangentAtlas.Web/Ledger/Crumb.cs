// <copyright file="Crumb.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A step of the breadcrumb trail: a page above this one, and its address.</summary>
public sealed record Crumb(string Label, string Href);
