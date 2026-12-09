// <copyright file="ReserveChoice.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A security a personal index can hold as its reserve asset: the trading broker's settlement asset (its cash) or one of the
/// securities it offers (its listings).  Tangent Atlas lists what the broker offers, and chooses and recommends none.
/// </summary>
/// <param name="AssetId">The asset.</param>
/// <param name="Symbol">Its ticker, or its currency's code for cash.</param>
/// <param name="Name">Its name, as the broker lists it.</param>
/// <param name="Currency">Its currency.</param>
/// <param name="IsCash">Whether it is the broker's cash (its settlement asset).</param>
public sealed record ReserveChoice(Guid AssetId, string Symbol, string Name, string Currency, bool IsCash);
