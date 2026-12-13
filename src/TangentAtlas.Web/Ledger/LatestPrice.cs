// <copyright file="LatestPrice.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A security's latest price as the ledger has it (founder, December 12): the broker's quote, or last night's close where the
/// broker has nothing for today.  The website's one price: it has no other.
/// </summary>
/// <param name="Price">The price, as quoted, in the listing's currency.</param>
/// <param name="AsOf">When: the quote's time, or the close's.</param>
public sealed record LatestPrice(decimal Price, DateTimeOffset AsOf);
