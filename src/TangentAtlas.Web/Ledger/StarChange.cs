// <copyright file="StarChange.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A star put on or taken off a member.</summary>
public sealed record StarChange(Guid NodeId, bool Starred);
