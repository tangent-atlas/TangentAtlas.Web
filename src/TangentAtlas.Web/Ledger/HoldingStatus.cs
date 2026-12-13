// <copyright file="HoldingStatus.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// The status symbol on a holding's line, and in the upper left of its tile (founder, December 9; state-machine design §15),
/// least serious first: a line shows the most serious that applies.
/// </summary>
public enum HoldingStatus
{
    /// <summary>Off its target: the next run will trade it, or the run decided a trade not yet at the broker.</summary>
    OutOfBalance,

    /// <summary>Its trade is at the broker.</summary>
    Executing,

    /// <summary>
    /// On the portfolio's restricted list (founder, December 11): shown in the same place as the others, outranking a trade's
    /// status but not a warning or an error.  Only drawn: the ledger's statuses never set it.
    /// </summary>
    Restricted,

    /// <summary>Something to look at.</summary>
    Warning,

    /// <summary>A trade that didn't fill, waiting to be cleared.</summary>
    Error,
}
