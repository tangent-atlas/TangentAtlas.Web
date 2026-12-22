// <copyright file="Choice.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.People;

/// <summary>One of the answers a person can choose.</summary>
/// <param name="Value">How the ledger keeps it.</param>
/// <param name="Label">How it reads.</param>
public sealed record Choice(string Value, string Label);
