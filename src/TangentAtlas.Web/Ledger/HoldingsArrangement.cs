// <copyright file="HoldingsArrangement.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// The portfolio page's one Holdings card (founder, December 2: one card for every holding, replacing a card per asset class),
/// arranged as File Explorer arranges a folder: grouped (by asset class, the default, or by a classification scheme), or flat.
/// Choosing a sort lays the holdings out flat in that order, cash, stocks and funds together (founder: "if I want to see
/// holdings by weight, then I'd select 'Weight' … and all holdings … would be sorted by weight"); choosing a grouping keeps
/// the sort within each group.
/// </summary>
public static class HoldingsArrangement
{
    /// <summary>Grouped by asset class, cash first (the default).</summary>
    public const string ByAssetClass = "class";

    /// <summary>
    /// Grouped by the account each holding is held in (founder, December 8): a security held in two accounts is a line in
    /// each, with that account's part; what isn't held yet is a group of its own, last.
    /// </summary>
    public const string ByAccount = "account";

    /// <summary>The heading of the lines not held in any account yet (a model's lines still to buy).</summary>
    public const string NotHeldYet = "Not held yet";

    /// <summary>Not grouped: every holding in one order.</summary>
    public const string Flat = "none";

    /// <summary>The heading for a holding a scheme doesn't classify.</summary>
    public const string Unclassified = "Unclassified";

    /// <summary>Gets our own groupings, as the Group by menu lists them.</summary>
    public static IReadOnlyList<HoldingsGrouping> Ours { get; } =
    [
        new(ByAssetClass, "Asset class", null, true),
        new(Flat, "None", null, true),
    ];

    /// <summary>
    /// Gets the third parties' classification schemes (founder, December 2: SIC codes and other schemes, several, to be
    /// filled later).  Each is offered once its classifications are loaded; until then the menu shows it, off.
    /// </summary>
    public static IReadOnlyList<HoldingsGrouping> Schemes { get; } =
    [
        new("gics-sector", "Sector", "GICS · EODHD", false),
        new("gics-industry", "Industry", "GICS · EODHD", false),
        new("sic", "Industry", "SIC · SEC EDGAR", false),
    ];

    /// <summary>Whether a key names a grouping the menu offers and can be chosen now.</summary>
    public static bool IsChoosable(string? key) => Ours.Concat(Schemes).Any(grouping => grouping.Key == key && grouping.IsAvailable);

    /// <summary>The holdings, arranged.</summary>
    /// <param name="groups">The holdings by asset class (<see cref="Workspace.Groups"/>), cash first.</param>
    /// <param name="grouping">A grouping's key.</param>
    /// <param name="sort">The order within each group (or of all of them, flat).</param>
    /// <param name="descending">Largest or Z first.</param>
    /// <param name="weightOf">A line's weight for sorting by weight; its weight now when not given.</param>
    /// <param name="keepOrder">An asset class whose lines keep the order given when sorted by value or weight, grouped (a personal index's stocks, in its ranking's order).</param>
    /// <param name="rankOf">A line's place in the ranking the personal index draws from; null for a line not in it.</param>
    /// <param name="classifications">A scheme's classification of each symbol, when grouped by one.</param>
    /// <returns>The groups: one, unheaded, when flat.</returns>
    public static IReadOnlyList<HoldingsSection> Arrange(
        IReadOnlyList<WorkspaceGroup> groups,
        string grouping,
        TileSort sort,
        bool descending,
        Func<WorkspaceLine, decimal?>? weightOf = null,
        AssetClass? keepOrder = null,
        Func<WorkspaceLine, int?>? rankOf = null,
        IReadOnlyDictionary<string, string>? classifications = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var all = groups.SelectMany(group => group.Lines).ToArray();
        var gross = all.Any(line => line.Value is null) ? (decimal?)null : all.Sum(line => Math.Abs(line.Value!.Value));

        if (grouping == ByAssetClass)
        {
            IReadOnlyList<WorkspaceLine> LinesOf(WorkspaceGroup group) => keepOrder == group.Class && sort is TileSort.Value or TileSort.Weight
                ? (rankOf is not null ? ByRank(group.Lines, !descending, rankOf) : descending ? group.Lines : [.. group.Lines.Reverse()])
                : Order(group.Lines, sort, descending, weightOf, rankOf);
            return [.. groups.Select(group => new HoldingsSection(group.Class.ToString(), AssetClasses.Label(group.Class), group.Class, group.Value, group.Share, LinesOf(group)))];
        }

        if (grouping == ByAccount)
        {
            // Each account's part of a line, at its own value and weight; the target is the portfolio's, so it stays only on a
            // line held in one account.
            var parts = all.SelectMany(line => line.Accounts is { Count: > 0 } accounts
                ? accounts.Select(share => (Account: share.AccountName, Id: share.AccountId.ToString(), Line: accounts.Count == 1
                    ? line
                    : line with
                    {
                        Quantity = share.Quantity,
                        Value = share.Value,
                        Weight = share.Value is { } value && gross is > 0m ? value / gross.Value : null,
                        Target = null,
                        Accounts = [share],
                    }))
                : [(Account: NotHeldYet, Id: NotHeldYet, Line: line)]);
            return
            [
                .. parts.GroupBy(part => (part.Id, part.Account))
                    .Select(members => Section(members.Key.Id, members.Key.Account, [.. members.Select(part => part.Line)], gross, sort, descending, weightOf, rankOf))
                    .OrderBy(section => section.Key == NotHeldYet ? 1 : 0)
                    .ThenByDescending(section => section.Value ?? decimal.MinValue)
                    .ThenBy(section => section.Label, StringComparer.CurrentCulture),
            ];
        }

        if (grouping != Flat && classifications is not null)
        {
            return
            [
                .. all.GroupBy(line => line.IsCash ? AssetClasses.Label(AssetClass.Cash) : classifications.GetValueOrDefault(line.Symbol) ?? Unclassified, StringComparer.Ordinal)
                    .Select(members => Section(members.Key, members.Key, members.ToArray(), gross, sort, descending, weightOf, rankOf))
                    .OrderBy(section => section.Label == AssetClasses.Label(AssetClass.Cash) ? 0 : section.Label == Unclassified ? 2 : 1)
                    .ThenByDescending(section => section.Value ?? decimal.MinValue)
                    .ThenBy(section => section.Label, StringComparer.CurrentCulture),
            ];
        }

        return all.Length == 0 ? [] : [Section(Flat, "All holdings", all, gross, sort, descending, weightOf, rankOf)];
    }

    /// <summary>
    /// The holdings in an order: by value, weight, ticker, name, shares or rank.  A restricted (dead) line keeps its place among
    /// the others in its own group's order, and by rank; flat by value, weight or shares, it sorts by what it shows.
    /// </summary>
    private static IReadOnlyList<WorkspaceLine> Order(IReadOnlyList<WorkspaceLine> lines, TileSort sort, bool descending, Func<WorkspaceLine, decimal?>? weightOf, Func<WorkspaceLine, int?>? rankOf) =>
        sort switch
        {
            TileSort.Rank when rankOf is not null => ByRank(lines, descending, rankOf),
            TileSort.Weight when weightOf is not null => [.. (descending ? lines.OrderByDescending(line => weightOf(line) ?? decimal.MinValue) : lines.OrderBy(line => weightOf(line) ?? decimal.MinValue)).ThenBy(line => line.Symbol, StringComparer.Ordinal)],
            _ => Workspace.Sort(lines, sort, descending),
        };

    /// <summary>
    /// The lines in the ranking's order (founder, December 23: a company restricted or sold stays where it is): cash first and
    /// what isn't ranked last, whichever way the ranked ones run.
    /// </summary>
    private static IReadOnlyList<WorkspaceLine> ByRank(IReadOnlyList<WorkspaceLine> lines, bool descending, Func<WorkspaceLine, int?> rankOf)
    {
        var ranked = lines
            .Select(line => (Line: line, Rank: line.IsCash ? null : rankOf(line)))
            .OrderBy(item => item.Line.IsCash ? 0 : item.Rank is null ? 2 : 1)
            .ThenBy(item => item.Rank is { } rank ? (descending ? -rank : rank) : 0)
            .ThenBy(item => item.Line.Symbol, StringComparer.Ordinal);
        return [.. ranked.Select(item => item.Line)];
    }

    private static HoldingsSection Section(string key, string label, IReadOnlyList<WorkspaceLine> lines, decimal? gross, TileSort sort, bool descending, Func<WorkspaceLine, decimal?>? weightOf, Func<WorkspaceLine, int?>? rankOf)
    {
        decimal? value = lines.Any(line => line.Value is null) ? null : lines.Sum(line => line.Value!.Value);
        decimal? share = value is not null && gross is > 0m ? lines.Sum(line => Math.Abs(line.Value!.Value)) / gross.Value : null;
        return new HoldingsSection(key, label, null, value, share, Order(lines, sort, descending, weightOf, rankOf));
    }
}
