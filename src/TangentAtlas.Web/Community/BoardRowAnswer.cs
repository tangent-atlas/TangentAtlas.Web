// <copyright file="BoardRowAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

/// <summary>One portfolio on the leaderboard, as the ledger answers it.</summary>
/// <param name="ProfileId">Whose it is.</param>
/// <param name="DisplayName">Their public name.</param>
/// <param name="AvatarId">Their picture, or null.</param>
/// <param name="PublicName">What they call the portfolio.</param>
/// <param name="Rank">Its place; null while it has no score.</param>
/// <param name="Moved">How many places it has risen in a week (fallen, if negative); null if it had none then.</param>
/// <param name="SharpeRatio">Its score; null if it can't be measured, as are the other figures.</param>
/// <param name="TotalReturn">Its return, as a fraction.</param>
/// <param name="Volatility">Its volatility, as a fraction.</param>
/// <param name="MaximumDrawdown">Its worst fall from a peak, as a fraction.</param>
/// <param name="Days">How many daily returns were measured.</param>
public sealed record BoardRowAnswer(Guid ProfileId, string DisplayName, Guid? AvatarId, string PublicName, int? Rank, int? Moved, decimal? SharpeRatio, decimal? TotalReturn, decimal? Volatility, decimal? MaximumDrawdown, int Days);
