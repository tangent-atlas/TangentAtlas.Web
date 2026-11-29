namespace TangentAtlas.Web.Ledger;

/// <summary>How an asset class's tile shows its holdings, as File Explorer's views do.</summary>
public enum TileView
{
    /// <summary>A tile per holding: its picture, ticker, weight and value.</summary>
    Icons,

    /// <summary>A short line per holding, in columns.</summary>
    List,

    /// <summary>A table: shares, price, value, weight and target.</summary>
    Details,
}

/// <summary>What an asset class's tile is sorted by.</summary>
public enum TileSort
{
    Value,
    Weight,
    Ticker,
    Name,
    Shares,
}

/// <summary>One line of the portfolio page: a holding across its accounts, or a security added and not yet committed.</summary>
/// <param name="Key">Its identity on the page: a security and its currency, or an account's cash.</param>
/// <param name="Symbol">Its ticker or currency code, which also names its picture.</param>
/// <param name="Name">Its full name, or for cash the account it is in.</param>
/// <param name="Value">Its value in the portfolio's currency; zero for a line just added.</param>
/// <param name="Weight">Its share of the portfolio.</param>
/// <param name="Target">Its model's weight for it, when the model names it.</param>
/// <param name="IsAdded">Added on this page and not yet committed: in the model with no weight.</param>
/// <param name="IsUnweighted">In the model with no weight (model-lines-design.md): held as it is, neither bought nor sold.</param>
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
    bool IsUnweighted = false)
{
    /// <summary>Whether it is restricted: a dead tile, never bought, sold where held.</summary>
    public bool IsRestricted => Restriction is not null;

    /// <summary>
    /// Whether it can be dragged out, removed or restricted.  Cash can't: it is what the rest leaves, the settlement
    /// currency's line (model-lines-design.md).  A restricted line can only be allowed.
    /// </summary>
    public bool IsRemovable => !IsCash && !IsRestricted;

    /// <summary>Whether this portfolio can allow it: it set the restriction itself (a parent's is a hard no).</summary>
    public bool CanAllow => Restriction is { IsInherited: false };
}

/// <summary>One asset class's tile: its lines, their value and their share of the portfolio.</summary>
public sealed record WorkspaceGroup(AssetClass Class, decimal? Value, decimal? Share, IReadOnlyList<WorkspaceLine> Lines);

/// <summary>
/// The portfolio page's holdings, grouped by asset class into tiles, cash first (founder, November 27), with what the
/// person has added or removed on the page and not yet committed.
/// </summary>
public static class Workspace
{
    /// <summary>The key of a security on the page: its symbol and its currency (PMD|SPY and USD|SPY are two).</summary>
    public static string KeyOf(string symbol, string currency) => $"{currency}|{symbol}";

    /// <summary>The key of a holding.</summary>
    public static string KeyOf(HoldingView holding)
    {
        ArgumentNullException.ThrowIfNull(holding);
        return holding.IsCash ? $"cash|{holding.SecurityCurrency}|{holding.Name}" : KeyOf(holding.Symbol, holding.SecurityCurrency);
    }

    /// <summary>
    /// The tiles: each class the portfolio holds or has been given on the page, in the page's order, its lines largest
    /// first.  A removed line is left out; an added one is a line of no value.  Names come from the ledger's list where
    /// the household has only a ticker.
    /// </summary>
    public static IReadOnlyList<WorkspaceGroup> Groups(
        PortfolioView portfolio,
        IEnumerable<SecurityChoice> added,
        IReadOnlySet<string> removed,
        IReadOnlyDictionary<string, string>? names = null,
        IReadOnlyDictionary<string, AssetClass>? classes = null)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(removed);
        var restrictions = (portfolio.Restrictions ?? []).ToDictionary(restriction => RestrictionKeyOf(restriction.Scheme, restriction.Code), StringComparer.Ordinal);
        // With a risk setting the weights are relative: a line's target is its weight times the share its thermostat invests.
        var targets = (portfolio.Model?.Lines ?? []).Where(line => line.Class != AssetClass.Cash).ToDictionary(line => KeyOf(line.Symbol, line.SecurityCurrency), line => line.Fraction is { } fraction ? fraction * (portfolio.Model!.ShareIn(line.SecurityCurrency) ?? 0m) : (decimal?)null);
        bool Unweighted(string key) => targets.TryGetValue(key, out var fraction) && fraction is null;
        var held = portfolio.Holdings
            .Select(holding => new WorkspaceLine(
                KeyOf(holding),
                holding.Symbol,
                holding.IsCash ? holding.Name : NameOf(holding, names),
                holding.Class,
                holding.SecurityCurrency,
                holding.Quantity,
                holding.Price,
                holding.MarketValue,
                holding.Weight,
                holding.IsCash ? null : targets.TryGetValue(KeyOf(holding.Symbol, holding.SecurityCurrency), out var target) ? target : null,
                holding.IsCash,
                false,
                holding.IsCash ? null : restrictions.GetValueOrDefault(RestrictionKeyOf(AtlasLedger.Model.SymbolScheme.Ticker, holding.Symbol)),
                !holding.IsCash && Unweighted(KeyOf(holding.Symbol, holding.SecurityCurrency))))
            .ToList();
        var keys = held.Select(line => line.Key).ToHashSet(StringComparer.Ordinal);

        // A line of the model not held yet (model-lines-design.md): shown with no value, its weight (if any) its target.  A
        // line of zero not held is gone: what it said to sell is sold.
        foreach (var line in (portfolio.Model?.Lines ?? []).Where(line => line.Class != AssetClass.Cash && line.Fraction != 0m))
        {
            var key = KeyOf(line.Symbol, line.SecurityCurrency);
            if (keys.Add(key))
            {
                held.Add(new WorkspaceLine(key, line.Symbol, names?.GetValueOrDefault(line.Symbol) ?? line.Symbol, line.Class, line.SecurityCurrency, 0m, null, 0m, 0m, targets.GetValueOrDefault(key), false, false,
                    restrictions.GetValueOrDefault(RestrictionKeyOf(AtlasLedger.Model.SymbolScheme.Ticker, line.Symbol)), line.Fraction is null));
            }
        }

        foreach (var choice in added)
        {
            var key = KeyOf(choice.Symbol, choice.Currency);
            if (keys.Add(key))
            {
                held.Add(new WorkspaceLine(key, choice.Symbol, choice.Name, choice.Class, choice.Currency, 0m, null, 0m, 0m, null, false, true));
            }
        }

        // A restricted security not held is a dead tile too, in its class (from the household's or the list's, else stocks).
        var restrictedHeld = held.Where(line => line.IsRestricted).Select(line => line.Symbol.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var restriction in restrictions.Values.Where(restriction => restriction.Scheme == AtlasLedger.Model.SymbolScheme.Ticker && !restrictedHeld.Contains(restriction.Code.ToUpperInvariant())))
        {
            var key = KeyOf(restriction.Code, portfolio.BaseCurrency);
            held.RemoveAll(line => line.Key == key && line.IsAdded);
            var assetClass = classes?.GetValueOrDefault(restriction.Code) ?? AssetClass.Stocks;
            held.Add(new WorkspaceLine(key, restriction.Code, names?.GetValueOrDefault(restriction.Code) ?? restriction.Code, assetClass, portfolio.BaseCurrency, 0m, null, 0m, 0m, null, false, false, restriction));
        }

        var lines = held.Where(line => !removed.Contains(line.Key)).ToArray();
        var gross = lines.Any(line => line.Value is null) ? (decimal?)null : lines.Sum(line => Math.Abs(line.Value!.Value));
        return
        [
            .. AssetClasses.WorkspaceOrder
                .Select(assetClass => lines.Where(line => line.Class == assetClass).ToArray())
                .Where(members => members.Length > 0)
                .Select(members =>
                {
                    decimal? value = members.Any(line => line.Value is null) ? null : members.Sum(line => line.Value!.Value);
                    decimal? share = value is not null && gross is > 0m ? members.Sum(line => Math.Abs(line.Value!.Value)) / gross.Value : null;
                    return new WorkspaceGroup(members[0].Class, value, share, Sort(members, TileSort.Value, descending: true));
                }),
        ];
    }

    /// <summary>A holding's name: the household's, or the ledger's list's where the household has only the ticker.</summary>
    private static string NameOf(HoldingView holding, IReadOnlyDictionary<string, string>? names)
    {
        var name = holding.FullName ?? holding.Name;
        return (string.IsNullOrWhiteSpace(name) || string.Equals(name, holding.Symbol, StringComparison.OrdinalIgnoreCase)) && names?.GetValueOrDefault(holding.Symbol) is { } listed ? listed : name;
    }

    /// <summary>The key a restriction and a holding are matched on: the scheme and the code, upper case; never the currency.</summary>
    public static string RestrictionKeyOf(string scheme, string code) => $"{scheme}|{code.Trim().ToUpperInvariant()}";

    /// <summary>
    /// A tile's lines in an order: by value or weight (the same order), ticker, name or shares.  A restricted (dead) line
    /// keeps its place among the others (founder, November 27: the gap it leaves stays visible, and restricting or allowing
    /// moves nothing).
    /// </summary>
    public static IReadOnlyList<WorkspaceLine> Sort(IEnumerable<WorkspaceLine> lines, TileSort sort, bool descending)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return [.. SortLines(lines, sort, descending)];
    }

    private static IEnumerable<WorkspaceLine> SortLines(IEnumerable<WorkspaceLine> lines, TileSort sort, bool descending)
    {
        IOrderedEnumerable<WorkspaceLine> ordered = sort switch
        {
            TileSort.Ticker => Order(lines, line => line.Symbol, descending, StringComparer.Ordinal),
            TileSort.Name => Order(lines, line => line.Name, descending, StringComparer.CurrentCultureIgnoreCase),
            TileSort.Shares => Order(lines, line => line.Quantity, descending, Comparer<decimal>.Default),
            _ => Order(lines, line => line.Value ?? decimal.MinValue, descending, Comparer<decimal>.Default),
        };
        return ordered.ThenBy(line => line.Symbol, StringComparer.Ordinal).ThenBy(line => line.Name, StringComparer.Ordinal);
    }

    /// <summary>The direction a sort starts in: words A to Z, numbers largest first.</summary>
    public static bool StartsDescending(TileSort sort) => sort is TileSort.Value or TileSort.Weight or TileSort.Shares;

    private static IOrderedEnumerable<WorkspaceLine> Order<TKey>(IEnumerable<WorkspaceLine> lines, Func<WorkspaceLine, TKey> key, bool descending, IComparer<TKey> comparer) =>
        descending ? lines.OrderByDescending(key, comparer) : lines.OrderBy(key, comparer);
}
