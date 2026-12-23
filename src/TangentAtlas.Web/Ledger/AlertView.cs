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
/// <param name="NodeId">What it's about, in the ledger.</param>
/// <param name="RowVersion">The version of the ledger's row.</param>
/// <param name="IsCleared">Whether the person cleared it: still true, but no longer shown to them as new.</param>
public sealed record AlertView(Guid AlertId, AlertSeverity Severity, string Message, string Subject, string? Href, string? Detail = null, Guid NodeId = default, long RowVersion = 0, bool IsCleared = false)
{
    private const string ClearedPrefix = "alert.cleared.";

    /// <summary>Gets the setting that remembers the person cleared it.</summary>
    public string ClearedSetting => ClearedSettingOf(this.AlertId);

    /// <summary>
    /// Gets what that setting holds: the version of the alert that was cleared.  The ledger never changes an alert in place: one
    /// whose particulars change, or that ends and comes back, is a new row with a new version, so it is shown again.
    /// </summary>
    public string ClearedValue => ClearedValueOf(this.RowVersion);

    /// <summary>Gets its place in a list: errors, then warnings, then information.</summary>
    public int Rank => this.Severity switch { AlertSeverity.Error => 0, AlertSeverity.Warning => 1, _ => 2 };

    /// <summary>The name of the setting that remembers an alert was cleared.</summary>
    public static string ClearedSettingOf(Guid alertId) => $"{ClearedPrefix}{alertId:N}";

    /// <summary>What that setting holds for a version of the alert.</summary>
    public static string ClearedValueOf(long rowVersion) => rowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
