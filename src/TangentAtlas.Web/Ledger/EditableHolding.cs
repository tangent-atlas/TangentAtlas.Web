// <copyright file="EditableHolding.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>A holding of the account being edited, as the person's Replica has it.</summary>
/// <param name="Symbol">Its ticker.</param>
/// <param name="Price">Its latest price, if there is one.</param>
public sealed record EditableHolding(Guid AssetId, string Symbol, AssetType Kind, decimal Quantity, decimal? Price);
