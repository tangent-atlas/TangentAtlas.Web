// <copyright file="MarketRankingsAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The ledger's kept rankings of an index (<c>GET v1/tenants/{tenantId}/market/rankings</c>), oldest first.</summary>
/// <param name="IndexCode">The index ("TA500").</param>
/// <param name="Rankings">Its rankings.</param>
public sealed record MarketRankingsAnswer(string IndexCode, IReadOnlyList<MarketRankingAnswer> Rankings);
