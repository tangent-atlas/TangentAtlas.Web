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
    /// <returns>The groups.</returns>
    public static IReadOnlyList<WorkspaceGroup> Groups(PortfolioView portfolio, IReadOnlyList<WorkspaceGroup> groups, MarketRankingAnswer ranking, int companies)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(ranking);
        var stocks = groups.FirstOrDefault(group => group.Class == AssetClass.Stocks);
        var existing = stocks?.Lines ?? [];
        var held = existing.Where(line => !line.IsRestricted).ToDictionary(line => NewPortfolios.Normalize(line.Symbol), StringComparer.Ordinal);
        var dead = existing.Where(line => line.IsRestricted).ToDictionary(line => NewPortfolios.Normalize(line.Symbol), StringComparer.Ordinal);
        var restrictions = (portfolio.Restrictions ?? []).Where(restriction => restriction.Scheme == SymbolScheme.Ticker).ToDictionary(restriction => NewPortfolios.Normalize(restriction.Code), StringComparer.Ordinal);
        var currency = portfolio.BaseCurrency ?? (existing.Count > 0 ? existing[0].Currency : "USD");
        var (members, passed) = PersonalIndex.Members(ranking, companies, restrictions.Keys.ToHashSet(StringComparer.Ordinal));
        var ranked = members.Select(member => (member.Company, Weight: (decimal?)member.Weight))
            .Concat(passed.Select(company => (Company: company, Weight: (decimal?)null)))
            .OrderBy(item => item.Company.Rank);
        var lines = new List<WorkspaceLine>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (company, weight) in ranked)
        {
            var ticker = NewPortfolios.Normalize(company.Ticker);
            used.Add(ticker);
            if (weight is null)
            {
                lines.Add(dead.GetValueOrDefault(ticker) ?? new WorkspaceLine(Workspace.KeyOf(ticker, currency), ticker, company.Name, AssetClass.Stocks, currency, 0m, null, 0m, 0m, null, false, false, restrictions[ticker]));
            }
            else if (held.TryGetValue(ticker, out var line))
            {
                lines.Add(line with { Target = weight });
            }
            else
            {
                lines.Add(new WorkspaceLine(Workspace.KeyOf(ticker, currency), ticker, company.Name, AssetClass.Stocks, currency, 0m, null, 0m, 0m, weight, false, IsAdded: true));
            }
        }

        lines.AddRange(held.Where(pair => !used.Contains(pair.Key)).Select(pair => pair.Value with { Target = 0m, IsLeaving = true }));
        lines.AddRange(dead.Where(pair => !used.Contains(pair.Key)).Select(pair => pair.Value));
        var rest = groups.Where(group => group.Class != AssetClass.Stocks).ToList();
        if (lines.All(line => line.IsRestricted))
        {
            return rest;
        }

        var order = AssetClasses.WorkspaceOrder.ToList();
        return [.. rest.Append(new WorkspaceGroup(AssetClass.Stocks, stocks?.Value ?? 0m, stocks?.Share ?? 0m, lines)).OrderBy(group => order.IndexOf(group.Class))];
    }
}
