// <copyright file="DialRequest.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

using TangentAtlas.Web.Ledger;

/// <summary>The dials the person asked the concierge to set; null for one they didn't name.</summary>
/// <param name="Companies">How many companies.</param>
/// <param name="VolatilityPercent">The volatility target, in whole percents.</param>
/// <param name="RankedBy">What they are ranked by, as "Ranked by" says it: Size or Quality.</param>
public sealed record DialRequest(int? Companies, int? VolatilityPercent, string? RankedBy)
{
    /// <summary>Gets a value indicating whether the dials can take it, and there is something to set.</summary>
    public bool IsValid =>
        (this.Companies, this.VolatilityPercent, this.RankedBy) is not (null, null, null)
        && this.Companies is null or (>= 0 and <= 100)
        && this.VolatilityPercent is null or (>= 0 and <= 30)
        && (this.RankedBy is null || this.IndexCode is not null);

    /// <summary>Gets the ranking's code; null when none was named, or it isn't one.</summary>
    public string? IndexCode => Management.Rankings.FirstOrDefault(ranking => string.Equals(ranking.Label, this.RankedBy, StringComparison.OrdinalIgnoreCase)).Code;
}
