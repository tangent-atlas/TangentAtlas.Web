// <copyright file="SecurityPlace.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>Where a security found on the Securities card stands in the portfolio.</summary>
public enum SecurityPlace
{
    /// <summary>Not in it: it can be added.</summary>
    Addable,

    /// <summary>Held, or in its model.</summary>
    Held,

    /// <summary>Added on the page, not yet committed.</summary>
    Added,

    /// <summary>Restricted here (by this portfolio or one above it).</summary>
    Restricted,
}
