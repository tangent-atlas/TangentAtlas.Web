// <copyright file="PersonalIndexTiles.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// A personal index's stocks on the portfolio page, as its Companies dial sets them (founder, December 1: "the stock
/// holdings window should at all times reflect the setting on this thermostat dial"): the ranking's first N companies not
/// restricted, by full market value, largest first, each at its weight; one not held yet is added; a restricted one passed
/// over keeps its place under its sign; a stock held that the setting leaves out is sold.  None held and none set: no
/// stocks card.
/// </summary>
public static class PersonalIndexTiles
{
    /// <summary>The page's groups with the stocks replaced by what the dial sets.</summary>
    /// <param name="portfolio">The portfolio.</param>
    /// <param name="groups">Its groups as held (<see cref="Workspace.Groups"/>).</param>
    /// <param name="ranking">The ranking in force.</param>
    /// <param name="companies">The dial's setting.</param>
    /// <param name="invested">
    /// The share of the whole portfolio in stocks (founder, December 11: a target is a share of the whole portfolio, at all
    /// times, so a stock's is its weight among the stocks times this); null while it isn't known, when the targets are too.
    /// </param>
    /// <param name="values">Each company's value at its ranking's rebalance, by the shared rule the ledger weighs by.</param>
    /// <param name="committedPrice">
    /// When the dial's companies are the committed model's, a ticker's last price (the ledger's, else last night's close);
    /// null while they aren't.  Committed, a company not held yet is the model's target, not an add (addendum-10, December 9:
    /// uncommitted changes show as Adds, committed ones as Target until bought), and a line the next run would trade shows
    /// Out of balance.
    /// </param>
    /// <param name="now">Now, for whether a rebalance is due; the clock's when null.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlyList<WorkspaceGroup> Groups(PortfolioView portfolio, IReadOnlyList<WorkspaceGroup> groups, MarketRankingAnswer ranking, int companies, decimal? invested, Func<RankedCompanyAnswer, decimal>? values = null, Func<string, decimal?>? committedPrice = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(ranking);
        var stocks = groups.FirstOrDefault(group => group.Class == AssetClass.Stocks);
        var existing = stocks?.Lines ?? [];
        var held = existing.Where(line => !line.IsRestricted).ToDictionary(line => NewPortfolios.Normalize(line.Symbol), StringComparer.Ordinal);
        var dead = existing.Where(line => line.IsRestricted).ToDictionary(line => NewPortfolios.Normalize(line.Symbol), StringComparer.Ordinal);
        var restrictions = (portfolio.Restrictions ?? []).Where(restriction => restriction.Scheme == SymbolScheme.Ticker).ToDictionary(restriction => NewPortfolios.Normalize(restriction.Code), StringComparer.Ordinal);
        var currency = portfolio.TradingCurrency;
        var (members, passed) = PersonalIndex.Members(ranking, companies, restrictions.Keys.ToHashSet(StringComparer.Ordinal), values);
        var ranked = members.Select(member => (member.Company, Weight: member.Weight * invested))
            .Concat(passed.Select(company => (Company: company, Weight: (decimal?)null)))
            .OrderBy(item => item.Company.Rank);
        var lines = new List<WorkspaceLine>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (company, weight) in ranked)
        {
            var ticker = NewPortfolios.Normalize(company.Ticker);
            used.Add(ticker);
            if (!members.Any(member => member.Company == company))
            {
                lines.Add(dead.GetValueOrDefault(ticker) ?? new WorkspaceLine(Workspace.KeyOf(ticker, currency), ticker, company.Name, AssetClass.Stocks, currency, 0m, null, 0m, 0m, null, false, false, restrictions[ticker]));
            }
            else if (held.TryGetValue(ticker, out var line))
            {
                lines.Add(line with { Target = weight });
            }
            else
            {
                lines.Add(new WorkspaceLine(Workspace.KeyOf(ticker, currency), ticker, company.Name, AssetClass.Stocks, currency, 0m, committedPrice?.Invoke(ticker), 0m, 0m, weight, false, IsAdded: committedPrice is null));
            }
        }

        lines.AddRange(held.Where(pair => !used.Contains(pair.Key)).Select(pair => pair.Value with { Target = 0m, IsLeaving = true }));
        lines.AddRange(dead.Where(pair => !used.Contains(pair.Key)).Select(pair => pair.Value));

        // What the next run trades, as Workspace.Groups marks a fixed model's lines: each target, already a share of the whole
        // portfolio, of the currency's pool.  The same rule as the dial turns, before Commit Changes (founder, December 12: the
        // weight goes to zero and the sync sign comes on, where the rule says it would); a company being added has no shares
        // to be out of sync with, and keeps its "Adds".  The band is the ledger's: none for a change not yet committed (committing
        // it makes the next close a rebalance, where every holding trades to its weight), and none until that rebalance runs.
        var pool = groups.SelectMany(group => group.Lines).Where(line => line.Currency == currency && line.Value is not null).Sum(line => line.Value!.Value);
        var band = committedPrice is null ? 0m : Workspace.BandOf(portfolio.Model, now ?? DateTimeOffset.UtcNow);
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.Status is null && Workspace.IsOutOfBalance(line, pool, band))
            {
                lines[index] = line with { Status = HoldingStatus.OutOfBalance };
            }
        }

        var rest = groups.Where(group => group.Class != AssetClass.Stocks).ToList();
        if (lines.All(line => line.IsRestricted))
        {
            return rest;
        }

        // The cash beside them, out of sync when these trade in its currency.
        var cash = Workspace.WithCashInSync([.. rest.SelectMany(group => group.Lines), .. lines]).Where(line => line.IsCash).ToDictionary(line => line.Key, StringComparer.Ordinal);
        rest = [.. rest.Select(group => group with { Lines = [.. group.Lines.Select(line => line.IsCash ? cash[line.Key] : line)] })];
        var order = AssetClasses.WorkspaceOrder.ToList();
        return [.. rest.Append(new WorkspaceGroup(AssetClass.Stocks, stocks?.Value ?? 0m, stocks?.Share ?? 0m, lines)).OrderBy(group => order.IndexOf(group.Class))];
    }
}
