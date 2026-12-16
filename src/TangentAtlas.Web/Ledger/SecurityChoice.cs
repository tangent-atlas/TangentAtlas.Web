// <copyright file="SecurityChoice.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A security the portfolio page's search can offer.</summary>
/// <param name="Symbol">Its ticker, or a currency's code.</param>
/// <param name="Name">Its full name ("NVIDIA Corporation").</param>
/// <param name="Class">Its asset class, which decides the tile it goes in: never chosen apart from the ticker.</param>
/// <param name="Currency">The currency it is listed in (PMD for a Play Money listing).</param>
/// <param name="Description">What it is or does, when known: searched last.</param>
/// <param name="Size">Its weight among the choices for ties (the household's holding of it, or its company's size): larger
/// first.</param>
/// <param name="Exchange">The exchange it is listed on, as the ledger's list names it (NASDAQ, NYSE ARCA), when known.</param>
public sealed record SecurityChoice(string Symbol, string Name, AssetClass Class, string Currency, string? Description = null, decimal Size = 0m, string? Exchange = null);
