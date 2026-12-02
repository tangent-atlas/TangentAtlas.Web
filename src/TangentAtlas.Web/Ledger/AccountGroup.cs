// <copyright file="AccountGroup.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A group of accounts in the dashboard's accounts panel.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Kinds">What it holds, in words.</param>
/// <param name="Types">The ledger's kinds of account it holds.</param>
/// <param name="IsDebt">Whether its accounts are owed rather than owned.</param>
/// <param name="Page">Its own page, if it has one yet.</param>
public sealed record AccountGroup(string Name, string Kinds, string[] Types, bool IsDebt, string? Page);
