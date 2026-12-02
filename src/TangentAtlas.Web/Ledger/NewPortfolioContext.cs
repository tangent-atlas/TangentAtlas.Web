// <copyright file="NewPortfolioContext.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// What a new portfolio needs from the person's tenant: where it can go, what is already there (tickers, account numbers,
/// positions in the tree, the person's stars), and the Play Money broker and the Play Money its account holds.
/// </summary>
/// <param name="Tickers">The tickers the household knows, and what each is (a fund or a stock).</param>
/// <param name="PlayMoneyListings">The household's Play Money listings (PMD|SPY), by ticker: what a Play Money account holds.</param>
/// <param name="PlayMoneyId">The Play Money cash asset, if the household has one yet.</param>
public sealed record NewPortfolioContext(
    Guid TenantId,
    Guid HouseholdId,
    IReadOnlyList<PortfolioPlace> Places,
    IReadOnlyDictionary<Guid, int> NextPosition,
    IReadOnlyDictionary<string, (Guid AssetId, AssetType Kind)> Tickers,
    IReadOnlySet<string> AccountNumbers,
    Guid? PlayMoneyBrokerId,
    Guid? PlayMoneyId,
    Guid? MyUserId,
    int NextFavoritePosition,
    IReadOnlyList<MeasuredVolatility> Volatilities,
    IReadOnlyDictionary<string, Guid>? PlayMoneyListings = null);
