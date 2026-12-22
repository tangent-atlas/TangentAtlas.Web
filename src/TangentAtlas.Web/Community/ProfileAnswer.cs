// <copyright file="ProfileAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

/// <summary>The person's public profile, as the ledger answers it (<c>v1/me/profile</c>).</summary>
/// <param name="ProfileId">Its public key.</param>
/// <param name="DisplayName">The name others see.</param>
/// <param name="AvatarId">Their picture, or null to show initials.</param>
/// <param name="NameChangeableAt">When the name can next be changed.</param>
public sealed record ProfileAnswer(Guid ProfileId, string DisplayName, Guid? AvatarId, DateTimeOffset NameChangeableAt);
