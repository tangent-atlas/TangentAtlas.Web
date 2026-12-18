// <copyright file="MarketIndexesAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The indexes the ledger has rankings kept for (<c>GET v1/tenants/{tenantId}/market/rankings/indexes</c>).</summary>
/// <param name="IndexCodes">The index codes, in order ("TA500").</param>
public sealed record MarketIndexesAnswer(IReadOnlyList<string> IndexCodes);
