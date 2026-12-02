// <copyright file="ContentsViewChoice.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The person's choice of view while the site is open: one per browser tab, shared by every page they move to.</summary>
public sealed class ContentsViewChoice
{
    public ContentsView View { get; set; }
}
