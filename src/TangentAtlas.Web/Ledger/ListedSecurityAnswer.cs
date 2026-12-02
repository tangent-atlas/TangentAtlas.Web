// <copyright file="ListedSecurityAnswer.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A security on the ledger's US list, as it answers.</summary>
public sealed record ListedSecurityAnswer(string Code, string Name, string AssetType, string Exchange, string Currency);
