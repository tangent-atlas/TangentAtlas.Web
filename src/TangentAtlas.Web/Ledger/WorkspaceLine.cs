// <copyright file="WorkspaceLine.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>One line of the portfolio page: a holding across its accounts, or a security added and not yet committed.</summary>
/// <param name="Key">Its identity on the page: a security and its currency, or an account's cash.</param>
/// <param name="Symbol">Its ticker or currency code, which also names its picture.</param>
/// <param name="Name">Its full name, or for cash the account it is in.</param>
/// <param name="Value">Its value in the portfolio's currency; zero for a line just added.</param>
/// <param name="Weight">Its share of the portfolio.</param>
/// <param name="Target">Its model's weight for it, when the model names it.</param>
/// <param name="IsAdded">Added on this page and not yet committed: in the model with no weight.</param>
/// <param name="IsUnweighted">In the model with no weight (model-lines-design.md): held as it is, neither bought nor sold.</param>
/// <param name="IsLeaving">Held, but no longer in the personal index the dials set: sold at the rebalance once committed.</param>
public sealed record WorkspaceLine(
    string Key,
    string Symbol,
    string Name,
    AssetClass Class,
    string Currency,
    decimal Quantity,
    decimal? Price,
    decimal? Value,
    decimal? Weight,
    decimal? Target,
    bool IsCash,
    bool IsAdded,
    RestrictionView? Restriction = null,
    bool IsUnweighted = false,
    bool IsLeaving = false,
    IReadOnlyList<HoldingShare>? Accounts = null,
    HoldingStatus? Status = null,
    IReadOnlyList<Guid>? FailedTrades = null)
{
    /// <summary>Gets a value indicating whether whether it is restricted: a dead tile, never bought, sold where held.</summary>
    public bool IsRestricted => this.Restriction is not null;

    /// <summary>
    /// Gets a value indicating whether whether it can be dragged out, removed or restricted.  Cash can't: it is what the rest leaves, the settlement
    /// currency's line (model-lines-design.md).  A restricted line can only be allowed.
    /// </summary>
    public bool IsRemovable => !this.IsCash && !this.IsRestricted;

    /// <summary>Gets a value indicating whether it is a currency in the portfolio with none held: it can be removed, as any allocation of nothing can.</summary>
    public bool IsUnheldCash => this.IsCash && this.Quantity == 0m && this.Accounts is null or [];

    /// <summary>
    /// Gets where it is held, for the Details view's Account column (founder, December 8): the account's name, "2 accounts"
    /// when it is held in more than one, or empty when it isn't held yet.
    /// </summary>
    public string AccountLabel => this.Accounts switch
    {
        null or [] => string.Empty,
        [var only] => only.AccountName,
        var several => $"{several.Count} accounts",
    };

    /// <summary>Gets a value indicating whether whether this portfolio can allow it: it set the restriction itself (a parent's is a hard no).</summary>
    public bool CanAllow => this.Restriction is { IsInherited: false };
}
