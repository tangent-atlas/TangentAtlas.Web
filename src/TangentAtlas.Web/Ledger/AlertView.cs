// <copyright file="AlertView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>An error, a warning or information the ledger's rules raised (founder, November 28: a card of its own on the
/// dashboard, the whole list on the compliance page).</summary>
/// <param name="Message">What is wrong, in one plain sentence: all the dashboard shows.</param>
/// <param name="Subject">What it's about: an account, a portfolio, a security.</param>
/// <param name="Href">Its page, if it has one.</param>
/// <param name="Detail">The particulars, for the compliance page.</param>
public sealed record AlertView(Guid AlertId, AlertSeverity Severity, string Message, string Subject, string? Href, string? Detail = null)
{
    /// <summary>Gets its place in a list: errors, then warnings, then information.</summary>
    public int Rank => this.Severity switch { AlertSeverity.Error => 0, AlertSeverity.Warning => 1, _ => 2 };
}
