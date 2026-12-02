// <copyright file="HoldingsEditContext.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// What editing a Play Money account's holdings needs from the person's tenant: the account, its holdings and cash, and the
/// tickers the household already knows.
/// </summary>
/// <param name="IsPlayMoney">Whether the account is at the Play Money broker: only those are edited by hand.</param>
/// <param name="IsReadOnly">Whether it is read-only (checking, savings, a card, a loan): its cash is its balance.</param>
/// <param name="Cash">Its cash, in <paramref name="Currency"/> (negative for what is owed).</param>
/// <param name="Tickers">The tickers the household knows, and what each is (a fund or a stock): its listing in the
/// account's currency where there is one.</param>
/// <param name="CashId">The cash it holds, in its currency; null when the household has none yet (Play Money is added).</param>
/// <param name="IsGoverned">Whether a model governs it: the model trades it back at its next rebalance.</param>
/// <param name="Currency">The currency of the broker: Play Money at the Play Money broker.  Cash is entered in it, and a
/// security the household hasn't listed in it yet is added in it (PMD|SPY).</param>
/// <param name="Listings">The household's listings in that currency, by ticker.</param>
public sealed record HoldingsEditContext(
    Guid TenantId,
    Guid AccountId,
    bool IsPlayMoney,
    bool IsReadOnly,
    IReadOnlyList<EditableHolding> Holdings,
    decimal Cash,
    IReadOnlyDictionary<string, (Guid AssetId, AssetType Kind)> Tickers,
    Guid? CashId,
    bool IsGoverned,
    string Currency = Currencies.PlayMoney,
    IReadOnlyDictionary<string, Guid>? Listings = null);
