// <copyright file="Workspace.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;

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

    /// <summary>A company's place in the ranking a personal index draws from: selling or restricting it doesn't move it.</summary>
    Rank,
}

/// <summary>
/// The portfolio page's holdings, grouped by asset class into tiles, cash first (founder, November 27), with what the
/// person has added or removed on the page and not yet committed.
/// </summary>
public static class Workspace
{
    /// <summary>
    /// Whether a line is off its target by a trade the next run would make: its target in whole shares (rounded down, as the
    /// ledger's are) differs from what it holds, by at least the band's share of its currency's pool.  Cash, lines without a
    /// target, and restricted lines (the ledger sells those on its own rule) are never out of balance here.  A company being
    /// added is measured the same way, against none held (founder, December 13: it shows the sign too); with no price on the
    /// page yet, it is out of balance whenever it has a weight, which is a purchase.  Cash is the trades' other side: see
    /// <see cref="WithCashInSync"/>.
    /// </summary>
    public static bool IsOutOfBalance(WorkspaceLine line, decimal pool, decimal band)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.IsCash || line.IsRestricted || line.Target is not { } target || pool <= 0m)
        {
            return false;
        }

        var unit = line.Quantity != 0m && line.Value is { } value ? value / line.Quantity : line.Price;
        if (unit is not > 0m)
        {
            return line.IsAdded && line.Quantity == 0m && target > 0m;
        }

        var gap = Math.Floor(target * pool / unit.Value) - line.Quantity;
        return gap != 0m && Math.Abs(gap * unit.Value) >= band * pool;
    }

    /// <summary>
    /// The band the next run trades at, as the ledger's: none while a rebalance is due (the ledger sets the model's rebalance day
    /// to the next close whenever it rewrites its weights, and that day it trades every holding to its weight), else the
    /// model's.
    /// </summary>
    /// <param name="model">The model; none has no band.</param>
    /// <param name="now">Now.</param>
    /// <returns>The band, a fraction of the pool.</returns>
    public static decimal BandOf(ModelView? model, DateTimeOffset now)
    {
        if (model is null)
        {
            return 0m;
        }

        return RebalanceDue(model, now) is null ? model.Band : 0m;
    }

    /// <summary>
    /// When the portfolio trades next, in words, while its rebalance day is due (December 21: the thermostat measured again at the
    /// close, the ledger rewrote the weights for the next day's run, and the holdings' out-of-sync signs looked like a run that
    /// had failed).  The rebalancer never stops, so it says when it trades (founder, December 21), and not why: the page can't tell a new measure from a new ranking or a committed change.
    /// </summary>
    /// <param name="model">The model; none never rebalances.</param>
    /// <param name="lines">Every line on the page, as committed.</param>
    /// <param name="now">Now.</param>
    /// <returns>The note; null when no rebalance is due, or no line waits for one.</returns>
    public static string? RebalanceNote(ModelView? model, IEnumerable<WorkspaceLine> lines, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (model is null || RebalanceDue(model, now) is not { } day || !lines.Any(line => line.Status == HoldingStatus.OutOfBalance))
        {
            return null;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork).DateTime);
        var when = (day.DayNumber - today.DayNumber) switch
        {
            0 => "today",
            1 => "tomorrow",
            _ => "on " + day.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US")),
        };
        return $"Trades {when} at the close.";
    }

    /// <summary>
    /// Cash out of sync whenever the run trades in its currency (founder, December 13: turning the volatility target, the cash
    /// shows the sign): every purchase is paid from it and every sale paid into it, so it is out of sync exactly when a line in
    /// its currency is.  A cash line's own error, warning or trade status stands.
    /// </summary>
    /// <param name="lines">Every line on the page, cash and the rest.</param>
    /// <returns>The lines, each cash line's status set from the others.</returns>
    public static IReadOnlyList<WorkspaceLine> WithCashInSync(IReadOnlyList<WorkspaceLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var trading = lines.Where(line => !line.IsCash && line.Status == HoldingStatus.OutOfBalance).Select(line => line.Currency).ToHashSet(StringComparer.Ordinal);
        return [.. lines.Select(line => SyncedCash(line, trading))];
    }

    /// <summary>The key of a security on the page: its symbol and its currency (PMD|SPY and USD|SPY are two).</summary>
    public static string KeyOf(string symbol, string currency) => $"{currency}|{symbol}";

    /// <summary>
    /// The key of a security that can be added: a currency's is apart from a ticker's, so the US dollar and the fund whose
    /// ticker is USD are two.
    /// </summary>
    public static string KeyOf(SecurityChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice.Class == AssetClass.Cash ? CashKeyOf(choice.Currency) : KeyOf(choice.Symbol, choice.Currency);
    }

    /// <summary>The key of a model's line.</summary>
    public static string KeyOf(ModelLineView line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Class == AssetClass.Cash ? CashKeyOf(line.SecurityCurrency) : KeyOf(line.Symbol, line.SecurityCurrency);
    }

    /// <summary>The key of a currency, wherever it is held.</summary>
    public static string CashKeyOf(string currency) => $"cash|{currency}";

    /// <summary>The key of a holding.</summary>
    public static string KeyOf(HoldingView holding)
    {
        ArgumentNullException.ThrowIfNull(holding);
        return holding.IsCash ? $"cash|{holding.SecurityCurrency}|{(holding.Accounts is [var only] ? only.AccountId.ToString() : holding.Name)}" : KeyOf(holding.Symbol, holding.SecurityCurrency);
    }

    /// <summary>
    /// The tiles: each class the portfolio holds or has been given on the page, in the page's order, its lines largest
    /// first.  A removed line is left out; an added one is a line of no value.  Names come from the ledger's list where
    /// the household has only a ticker.  A line not held yet (the model's, or added) is priced by <paramref name="priceOf"/>,
    /// the ledger's latest price for a ticker in a currency, when it has one (founder, December 18: every security in a
    /// position or an allocation has a price).
    /// </summary>
    public static IReadOnlyList<WorkspaceGroup> Groups(
        PortfolioView portfolio,
        IEnumerable<SecurityChoice> added,
        IReadOnlySet<string> removed,
        IReadOnlyDictionary<string, string>? names = null,
        IReadOnlyDictionary<string, AssetClass>? classes = null,
        Func<string, string, decimal?>? priceOf = null)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(removed);
        var restrictions = (portfolio.Restrictions ?? []).ToDictionary(restriction => RestrictionKeyOf(restriction.Scheme, restriction.Code), StringComparer.Ordinal);

        // A line's target is the model's weight, exactly: a share of the whole portfolio for every kind of model (founder,
        // December 11; the ledger writes a personal index's rows that way, the thermostat's share in them).
        var targets = (portfolio.Model?.Lines ?? []).Where(line => line.Class != AssetClass.Cash).ToDictionary(line => KeyOf(line.Symbol, line.SecurityCurrency), line => line.Fraction);
        bool Unweighted(string key) => targets.TryGetValue(key, out var fraction) && fraction is null;

        // Cash is named as the asset it is ("Play Money Dollar"; founder, December 8), not by its account: the Account column
        // and grouping say where each line is held.
        static string CashName(HoldingView holding) => string.IsNullOrWhiteSpace(holding.FullName) ? holding.Name : holding.FullName;

        var held = portfolio.Holdings
            .Select(holding => new WorkspaceLine(
                KeyOf(holding),
                holding.Symbol,
                holding.IsCash ? CashName(holding) : NameOf(holding, names),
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
                !holding.IsCash && Unweighted(KeyOf(holding.Symbol, holding.SecurityCurrency)),
                Accounts: holding.Accounts,
                Status: holding.Status,
                FailedTrades: holding.FailedTrades))
            .ToList();
        var keys = held.Select(line => line.Key).ToHashSet(StringComparer.Ordinal);

        // A line of the model not held yet (model-lines-design.md): shown with no value, its weight (if any) its target.  A
        // line of zero not held is gone: what it said to sell is sold.
        foreach (var line in (portfolio.Model?.Lines ?? []).Where(line => line.Class != AssetClass.Cash && line.Fraction != 0m))
        {
            var key = KeyOf(line.Symbol, line.SecurityCurrency);
            if (keys.Add(key))
            {
                held.Add(new WorkspaceLine(
                    key,
                    line.Symbol,
                    names?.GetValueOrDefault(line.Symbol) ?? line.Symbol,
                    line.Class,
                    line.SecurityCurrency,
                    0m,
                    priceOf?.Invoke(line.Symbol, line.SecurityCurrency),
                    0m,
                    0m,
                    targets.GetValueOrDefault(key),
                    false,
                    false,
                    restrictions.GetValueOrDefault(RestrictionKeyOf(AtlasLedger.Model.SymbolScheme.Ticker, line.Symbol)),
                    line.Fraction is null));
            }
        }

        // A currency in its own model and not held yet, the same way (founder, December 15: cash is a holding like any other).
        var cashHeld = held.Where(line => line.IsCash).Select(line => line.Currency).ToHashSet(StringComparer.Ordinal);
        foreach (var line in (portfolio.Model is { TakesLines: true } own ? own.Lines : []).Where(line => line.Class == AssetClass.Cash && line.Fraction != 0m))
        {
            if (cashHeld.Add(line.SecurityCurrency))
            {
                var name = AtlasLedger.Model.CurrencyAssets.All.FirstOrDefault(currency => currency.Code == line.SecurityCurrency).Name ?? line.Symbol;
                held.Add(new WorkspaceLine(KeyOf(line), line.Symbol, name, line.Class, line.SecurityCurrency, 0m, null, 0m, 0m, null, true, false, IsUnweighted: true));
            }
        }

        foreach (var choice in added)
        {
            var isCash = choice.Class == AssetClass.Cash;
            var key = KeyOf(choice);
            if (isCash ? cashHeld.Add(choice.Currency) : keys.Add(key))
            {
                held.Add(new WorkspaceLine(key, choice.Symbol, choice.Name, choice.Class, choice.Currency, 0m, isCash ? null : priceOf?.Invoke(choice.Symbol, choice.Currency), 0m, 0m, null, isCash, true));
            }
        }

        // A restricted security not held is a dead tile too, in its class (from the household's or the list's, else stocks),
        // with its price: it can be followed without being held (founder, December 24).
        var restrictedHeld = held.Where(line => line.IsRestricted).Select(line => line.Symbol.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        foreach (var restriction in restrictions.Values.Where(restriction => restriction.Scheme == AtlasLedger.Model.SymbolScheme.Ticker && !restrictedHeld.Contains(restriction.Code.ToUpperInvariant())))
        {
            var key = KeyOf(restriction.Code, portfolio.TradingCurrency);
            held.RemoveAll(line => line.Key == key && line.IsAdded);

            // Not GetValueOrDefault: its default is Cash (0), which put an unknown company among the currencies.
            var assetClass = classes is not null && classes.TryGetValue(restriction.Code, out var known) ? known : AssetClass.Stocks;
            held.Add(new WorkspaceLine(key, restriction.Code, names?.GetValueOrDefault(restriction.Code) ?? restriction.Code, assetClass, portfolio.TradingCurrency, 0m, priceOf?.Invoke(restriction.Code, portfolio.TradingCurrency), 0m, 0m, null, false, false, restriction));
        }

        // Before the day's run, a line off its target shows Out of balance when the next run would trade it (state-machine
        // design §4): its target in whole shares (rounded down) differs from what it holds by a trade worth making, at least
        // the model's band of its currency's pool.  The ledger decides; this is what the page can see of it.
        var pools = held.Where(line => line.Value is not null).GroupBy(line => line.Currency, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Sum(line => line.Value!.Value), StringComparer.Ordinal);
        var band = BandOf(portfolio.Model, DateTimeOffset.UtcNow);
        held = [.. WithCashInSync([.. held.Select(line => line.Status is null && IsOutOfBalance(line, pools.GetValueOrDefault(line.Currency), band) ? line with { Status = HoldingStatus.OutOfBalance } : line)])];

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

    /// <summary>The direction a sort starts in: words A to Z, numbers largest first.</summary>
    public static bool StartsDescending(TileSort sort) => sort is TileSort.Value or TileSort.Weight or TileSort.Shares;

    /// <summary>A holding's name: the household's, or the ledger's list's where the household has only the ticker.</summary>
    private static string NameOf(HoldingView holding, IReadOnlyDictionary<string, string>? names)
    {
        var name = holding.FullName ?? holding.Name;
        return (string.IsNullOrWhiteSpace(name) || string.Equals(name, holding.Symbol, StringComparison.OrdinalIgnoreCase)) && names?.GetValueOrDefault(holding.Symbol) is { } listed ? listed : name;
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

    /// <summary>The model's rebalance day while it is due: to come, or today before the close.</summary>
    private static DateOnly? RebalanceDue(ModelView model, DateTimeOffset now)
    {
        var newYork = TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork);
        var today = DateOnly.FromDateTime(newYork.DateTime);
        return model.RebalanceDay is { } day && (day > today || (day == today && newYork.TimeOfDay < new TimeSpan(16, 0, 0))) ? day : null;
    }

    private static WorkspaceLine SyncedCash(WorkspaceLine line, HashSet<string> trading)
    {
        if (!line.IsCash || line.Status is not (null or HoldingStatus.OutOfBalance))
        {
            return line;
        }

        return line with { Status = trading.Contains(line.Currency) ? HoldingStatus.OutOfBalance : null };
    }

    private static IOrderedEnumerable<WorkspaceLine> Order<TKey>(IEnumerable<WorkspaceLine> lines, Func<WorkspaceLine, TKey> key, bool descending, IComparer<TKey> comparer) =>
        descending ? lines.OrderByDescending(key, comparer) : lines.OrderBy(key, comparer);
}
