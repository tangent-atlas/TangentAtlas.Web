// <copyright file="EntryAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

/// <summary>The portfolio the person has published, as the ledger answers it (<c>v1/me/leaderboard-entry</c>).</summary>
/// <param name="TenantId">The household it is in.</param>
/// <param name="PortfolioId">The portfolio.</param>
/// <param name="PublicName">What the leaderboard calls it.</param>
/// <param name="PublishedAt">When it was published.</param>
public sealed record EntryAnswer(Guid TenantId, Guid PortfolioId, string PublicName, DateTimeOffset PublishedAt);
