// <copyright file="ManagementContext.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// What changing a portfolio's mode needs, as the person's Replica has it.
/// </summary>
/// <param name="Portfolio">Its row, as it is.</param>
/// <param name="Name">Its name: the name of the model it gets.</param>
/// <param name="Governing">The model that governs it now, its own or a parent's, with all its settings; null when none does.</param>
/// <param name="OwnsModel">Whether that model is its own.</param>
/// <param name="OwnIndex">Its own model's index row, when its own model is a personal index.</param>
/// <param name="Parent">The nearest portfolio above it with a model: its name; null when there is none.</param>
/// <param name="Holdings">What it holds, cash aside: each kept as it is when it moves to target weights.</param>
/// <param name="Listings">The household's listings by their key on the page, to their asset.</param>
public sealed record ManagementContext(
    PortfolioDto Portfolio,
    string Name,
    ModelDto? Governing,
    bool OwnsModel,
    IndexModelDto? OwnIndex,
    string? Parent,
    IReadOnlyList<SecurityChoice> Holdings,
    IReadOnlyDictionary<string, Guid> Listings);
