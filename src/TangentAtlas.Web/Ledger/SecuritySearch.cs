using System.Globalization;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;

namespace TangentAtlas.Web.Ledger;

/// <summary>A security the portfolio page's search can offer.</summary>
/// <param name="Symbol">Its ticker, or a currency's code.</param>
/// <param name="Name">Its full name ("NVIDIA Corporation").</param>
/// <param name="Class">Its asset class, which decides the tile it goes in: never chosen apart from the ticker.</param>
/// <param name="Currency">The currency it is listed in (PMD for a Play Money listing).</param>
/// <param name="Description">What it is or does, when known: searched last.</param>
/// <param name="Size">Its weight among the choices for ties (the household's holding of it, or its company's size): larger
/// first.</param>
public sealed record SecurityChoice(string Symbol, string Name, AssetClass Class, string Currency, string? Description = null, decimal Size = 0m);

/// <summary>
/// The portfolio page's search, as investment sites do it: every word typed must match the ticker, the name, the asset
/// class or the description, and the best matches come first: the exact ticker, then a ticker that starts with it, a word
/// of the name that does, the name containing it, the class, then the description; ties go to the larger (what the household
/// holds), then the shorter ticker.  At most
/// <see cref="MostResults"/>.
/// </summary>
public static class SecuritySearch
{
    /// <summary>The most matches shown.</summary>
    public const int MostResults = 8;

    private static readonly char[] NameBreaks = [' ', '.', ',', '&', '-', '(', ')', '/'];

    /// <summary>The best matches for what was typed, best first; none for an empty query.</summary>
    public static IReadOnlyList<SecurityChoice> Find(string? query, IEnumerable<SecurityChoice> choices, int most = MostResults)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var words = (query ?? "").Trim().ToLower(CultureInfo.InvariantCulture).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        return
        [
            .. choices
                .Select(choice => (Choice: choice, Scores: words.Select(word => Score(word, choice)).ToArray()))
                .Where(item => item.Scores.All(score => score > 0))
                .OrderByDescending(item => item.Scores.Sum())
                .ThenByDescending(item => item.Choice.Size)
                .ThenBy(item => item.Choice.Symbol.Length)
                .ThenBy(item => item.Choice.Symbol, StringComparer.Ordinal)
                .Take(most)
                .Select(item => item.Choice),
        ];
    }

    /// <summary>
    /// What the search looks through: the household's own securities (with the list's name where the household has only the
    /// ticker), then the ledger's US list.  The household's come first among equal matches, being held.
    /// </summary>
    public static IReadOnlyList<SecurityChoice> Merge(IEnumerable<SecurityChoice> household, IEnumerable<SecurityChoice> listed, IReadOnlyDictionary<string, string>? names = null)
    {
        ArgumentNullException.ThrowIfNull(household);
        ArgumentNullException.ThrowIfNull(listed);
        var listedByKey = listed.GroupBy(KeyOf).ToDictionary(group => group.Key, group => group.First());
        var merged = new List<SecurityChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var choice in household)
        {
            var key = KeyOf(choice);
            if (!seen.Add(key))
            {
                continue;
            }

            var name = choice.Name;
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, choice.Symbol, StringComparison.OrdinalIgnoreCase))
            {
                name = listedByKey.TryGetValue(key, out var known) ? known.Name : names?.GetValueOrDefault(choice.Symbol) ?? choice.Name;
            }

            merged.Add(choice with { Name = name, Size = Math.Max(choice.Size, 1m) });
        }

        merged.AddRange(listedByKey.Where(pair => seen.Add(pair.Key)).Select(pair => pair.Value with { Size = 0m }));
        return merged;
    }

    private static string KeyOf(SecurityChoice choice) => $"{choice.Currency}|{choice.Symbol.ToUpperInvariant()}";

    /// <summary>How well one typed word matches a security; zero when it doesn't.</summary>
    public static int Score(string word, SecurityChoice choice)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(choice);
        var symbol = choice.Symbol.ToLower(CultureInfo.InvariantCulture);
        var name = choice.Name.ToLower(CultureInfo.InvariantCulture);
        if (symbol == word)
        {
            return 100;
        }

        if (symbol.StartsWith(word, StringComparison.Ordinal))
        {
            return 80;
        }

        if (name.Split(NameBreaks, StringSplitOptions.RemoveEmptyEntries).Any(part => part.StartsWith(word, StringComparison.Ordinal)))
        {
            return 60;
        }

        if (name.Contains(word, StringComparison.Ordinal))
        {
            return 40;
        }

        if (ClassWords(choice.Class).Any(part => part.StartsWith(word, StringComparison.Ordinal)))
        {
            return 30;
        }

        if (choice.Description is { } description
            && description.ToLower(CultureInfo.InvariantCulture).Split(NameBreaks, StringSplitOptions.RemoveEmptyEntries).Any(part => part.StartsWith(word, StringComparison.Ordinal)))
        {
            return 20;
        }

        return 0;
    }

    /// <summary>
    /// The household's securities listed in a currency, and that currency itself: what the search offers until the ledger
    /// keeps the full US list.  Read under the partition's lock by the caller.
    /// </summary>
    public static IReadOnlyList<SecurityChoice> ChoicesOf(LedgerPartition partition, string currency)
    {
        ArgumentNullException.ThrowIfNull(partition);
        var held = partition.Accounts
            .SelectMany(account => account.Positions)
            .GroupBy(position => position.AssetId)
            .ToDictionary(group => group.Key, group => group.Sum(position => position.Quantity * (position.Asset.EffectivePrice?.Price ?? 0m)));
        return
        [
            .. partition.Assets
                .Where(asset => asset.QuoteCurrency == currency)
                .Select(asset =>
                {
                    var node = asset.Node;
                    var symbol = asset.AssetType == AssetType.Cash
                        ? node.Symbols.Where(code => code.Scheme == SymbolScheme.Currency).Select(code => code.Code).FirstOrDefault() ?? asset.QuoteCurrency
                        : node.Symbols.Where(code => code.Scheme == SymbolScheme.Ticker).Select(code => code.Code).Order(StringComparer.Ordinal).FirstOrDefault();
                    if (symbol is null)
                    {
                        return null;
                    }

                    var name = !string.IsNullOrWhiteSpace(node.FullName) ? node.FullName : !string.IsNullOrWhiteSpace(node.DisplayName) ? node.DisplayName : symbol;
                    return new SecurityChoice(symbol, name, AssetClasses.Of(asset.AssetType), asset.QuoteCurrency, null, held.GetValueOrDefault(asset.AssetId));
                })
                .OfType<SecurityChoice>()
                .DistinctBy(choice => choice.Symbol)
                .OrderByDescending(choice => choice.Size)
                .ThenBy(choice => choice.Symbol, StringComparer.Ordinal),
        ];
    }

    private static string[] ClassWords(AssetClass assetClass) => assetClass switch
    {
        AssetClass.Cash => ["cash", "currency", "money"],
        AssetClass.Stocks => ["stock", "stocks", "equity", "share", "shares"],
        AssetClass.Funds => ["fund", "funds", "etf"],
        AssetClass.Bonds => ["bond", "bonds", "fixed", "income"],
        AssetClass.Crypto => ["crypto", "coin", "token"],
        AssetClass.Options => ["option", "options"],
        _ => ["future", "futures"],
    };
}
