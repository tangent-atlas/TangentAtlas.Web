// <copyright file="IndexMember.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A company a personal index holds, and its weight among the companies (before the thermostat's cash).</summary>
/// <param name="Company">The company, as ranked.</param>
/// <param name="Weight">Its weight: its market value's share of the members'.</param>
public sealed record IndexMember(RankedCompanyAnswer Company, decimal Weight);
