// <copyright file="NewPortfolios.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;

/// <summary>
/// Builds the ledger writes for a new portfolio.  Everything is created as one script of rows whose keys are made here (the
/// client supplies every key): the portfolio and its place in the tree, with no model and no accounts (founder, December 2:
/// create a portfolio, add a Play Money account to it, choose how it is managed), and the person's star.
/// </summary>
public static partial class NewPortfolios
{
    /// <summary>The longest name a portfolio or an account can have (the ledger's display name).</summary>
    public const int MaximumNameLength = 32;

    /// <summary>The longest description a portfolio or an account can have.</summary>
    public const int MaximumDescriptionLength = 255;

    /// <summary>The most Play Money an account starts with.</summary>
    public const decimal MaximumStartingCash = 100_000_000m;

    /// <summary>The Joe 10's thermostat window: 21 daily returns.</summary>
    public const int VolatilityWindow = 21;

    /// <summary>The Joe 10's band: no trade smaller than half a percent of the account.</summary>
    public const decimal Band = 0.005m;

    /// <summary>The Play Money broker's name, when the tenant has none yet.</summary>
    public const string PlayMoneyBroker = "Play Money Brokerage";

    private static readonly JsonSerializerOptions Json = LiveLedgers.Json;

    /// <summary>
    /// Gets the base currencies a new portfolio can have: Play Money (the default for now, founder, December 2: a portfolio in
    /// dollars with only a Play Money account can't pay for its purchases) and US dollars.  Its settings switch it to dollars
    /// (or any currency the household holds) once a dollar broker is linked.
    /// </summary>
    public static IReadOnlyList<string> BaseCurrencies { get; } = [Currencies.PlayMoney, Currencies.Dollar];

    /// <summary>
    /// Reads what a new portfolio needs from one tenant of the person's Replica, under its lock; null if the tenant has no
    /// household to put it in.
    /// </summary>
    public static NewPortfolioContext? ContextOf(LedgerPartition partition, Guid tenantId, Guid? myUserId)
    {
        ArgumentNullException.ThrowIfNull(partition);
        lock (partition.SyncRoot)
        {
            if (partition.Nodes.FirstOrDefault(node => node.NodeType == NodeType.Household && node.NodeStatus == NodeStatus.Active) is not { } household)
            {
                return null;
            }

            var places = new List<PortfolioPlace> { new(household.NodeId, "Top level", 0) };
            var volatilities = new List<MeasuredVolatility>();
            void Walk(Node node, int depth, HashSet<Guid> seen)
            {
                foreach (var child in node.EdgesByParent.OrderBy(edge => edge.Position).ThenBy(edge => edge.Child.DisplayName, StringComparer.CurrentCulture).Select(edge => edge.Child))
                {
                    if (child.NodeType != NodeType.Portfolio || child.NodeStatus != NodeStatus.Active || !seen.Add(child.NodeId))
                    {
                        continue;
                    }

                    places.Add(new PortfolioPlace(child.NodeId, child.DisplayName, depth));
                    var measuredIn = child.Portfolio?.BaseCurrency ?? Currencies.Dollar;
                    if (child.Portfolio?.PortfolioStatistics.FirstOrDefault(statistic => statistic.Currency == measuredIn) is { From: not null, Volatility: { } volatility })
                    {
                        volatilities.Add(new MeasuredVolatility(child.NodeId, child.DisplayName, volatility));
                    }

                    Walk(child, depth + 1, seen);
                }
            }

            Walk(household, 1, [household.NodeId]);
            var nextPosition = partition.Nodes
                .Where(node => node.NodeType is NodeType.Household or NodeType.Portfolio)
                .ToDictionary(node => node.NodeId, node => node.EdgesByParent.Select(edge => edge.Position).DefaultIfEmpty(-1).Max() + 1);

            // A model's weights name the dollar listing where there is one (the market's own); a Play Money account holds the
            // Play Money listing of the same ticker.
            var tickers = new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase);
            var playMoneyListings = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var symbol in partition.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker).OrderBy(symbol => symbol.Currency != Currencies.Dollar))
            {
                if (partition.FindAsset(symbol.NodeId) is { } asset)
                {
                    tickers.TryAdd(symbol.Code, (asset.AssetId, asset.AssetType));
                    if (symbol.Currency == Currencies.PlayMoney)
                    {
                        playMoneyListings[symbol.Code] = asset.AssetId;
                    }
                }
            }

            var playMoney = partition.FindSymbol(SymbolScheme.Currency, Currencies.PlayMoney, Currencies.PlayMoney)?.NodeId;
            var broker = partition.Institutions.Where(institution => institution.Source == EventSource.Simulator).OrderBy(institution => institution.InstitutionId).FirstOrDefault()?.InstitutionId;
            var numbers = partition.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Custodian).Select(symbol => symbol.Code)
                .Concat(partition.Accounts.Select(account => account.ExternalAccountId).OfType<string>())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var nextFavorite = myUserId is { } me ? partition.Favorites.Where(favorite => favorite.UserId == me).Select(favorite => favorite.Position).DefaultIfEmpty(-1).Max() + 1 : 0;
            return new NewPortfolioContext(tenantId, household.NodeId, places, nextPosition, tickers, numbers, broker, playMoney, myUserId, nextFavorite, volatilities, playMoneyListings);
        }
    }

    /// <summary>What is wrong with a plan, in the person's words; empty when it can be written.</summary>
    public static IReadOnlyList<string> Problems(NewPortfolioPlan plan, NewPortfolioContext context)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        var problems = new List<string>();
        NameProblems(plan.Name, plan.Description, problems);

        if (!BaseCurrencies.Contains(plan.BaseCurrency))
        {
            problems.Add("Choose its base currency.");
        }

        if (!context.Places.Any(place => place.NodeId == plan.ParentId))
        {
            problems.Add("Choose where it goes.");
        }

        return problems;
    }

    /// <summary>
    /// The writes for a plan with no problems.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="context">The tenant, as the person's Replica has it.</param>
    /// <param name="now">The time (the trading day the portfolio is in its place from).</param>
    /// <param name="newKey">Makes a new key.</param>
    public static NewPortfolioWrite Build(NewPortfolioPlan plan, NewPortfolioContext context, DateTimeOffset now, Func<Guid> newKey)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problems(plan, context) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(plan));
        }

        var rows = new List<LedgerScriptOperation>();
        void Insert<T>(string table, T row) => rows.Add(InsertRow(table, row));

        var name = plan.Name.Trim();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork).DateTime);
        var portfolioId = newKey();

        // The portfolio, last among its siblings, in its base currency, with no model (manual) and no accounts yet.
        Insert("Node", new NodeDto { NodeId = portfolioId, DisplayName = name, FullName = name, Description = DescriptionOf(plan.Description), NodeStatus = NodeStatus.Active, NodeType = NodeType.Portfolio });
        Insert("Portfolio", new PortfolioDto { PortfolioId = portfolioId, BaseCurrency = plan.BaseCurrency });
        Insert("Edge", new EdgeDto { ChildNodeId = portfolioId, ParentNodeId = plan.ParentId, Position = context.NextPosition.GetValueOrDefault(plan.ParentId), Since = today });

        if (plan.Star && context.MyUserId is { } me)
        {
            Insert("Favorite", new FavoriteDto { UserId = me, NodeId = portfolioId, Position = context.NextFavoritePosition });
        }

        return new NewPortfolioWrite(portfolioId, new LedgerScript(rows));
    }

    /// <summary>A ticker as the ledger keeps it: trimmed, in capitals.</summary>
    public static string Normalize(string? ticker) => (ticker ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>What is wrong with a name and a description: a name is required, and both have a limit.</summary>
    internal static void NameProblems(string? name, string? description, List<string> problems)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            problems.Add("Give it a name.");
        }
        else if (trimmed.Length > MaximumNameLength)
        {
            problems.Add($"Keep the name to {MaximumNameLength} characters.");
        }

        if ((description?.Trim().Length ?? 0) > MaximumDescriptionLength)
        {
            problems.Add($"Keep the description to {MaximumDescriptionLength} characters.");
        }
    }

    /// <summary>A description as the ledger keeps it: trimmed, or none.</summary>
    internal static string? DescriptionOf(string? description) => string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    /// <summary>The script row for an insert, serialized as the ledger reads it.</summary>
    internal static LedgerScriptOperation InsertRow<T>(string table, T row) => new("Insert", table, JsonSerializer.SerializeToElement(row, Json));

    /// <summary>An update: the row's key, and its new values with the version it was read at.</summary>
    internal static LedgerScriptOperation UpdateRow<TKey, T>(string table, TKey key, T row) => new("Update", table, JsonSerializer.SerializeToElement(row, Json), JsonSerializer.SerializeToElement(key, Json));

    /// <summary>A delete: the row's key, and the version it was read at.</summary>
    internal static LedgerScriptOperation DeleteRow<TKey>(string table, TKey key, long rowVersion) => new("Delete", table, null, JsonSerializer.SerializeToElement(key, Json), rowVersion);

    /// <summary>
    /// The rows for a listing the household doesn't have yet: its node, asset (in its currency), its fund or equity row, and
    /// its ticker in that currency, which the market feed and the market history price it by (a Play Money listing at its
    /// dollar listing's price).
    /// </summary>
    internal static (Guid AssetId, AssetType Kind) AddAsset(List<LedgerScriptOperation> rows, string ticker, AssetType kind, Func<Guid> newKey, string currency = Currencies.Dollar)
    {
        var asset = (AssetId: newKey(), Kind: kind == AssetType.Fund ? AssetType.Fund : AssetType.Equity);
        rows.Add(InsertRow("Node", new NodeDto { NodeId = asset.AssetId, DisplayName = Clip(ticker, MaximumNameLength), FullName = ticker, NodeStatus = NodeStatus.Active, NodeType = NodeType.Asset }));
        rows.Add(InsertRow("Asset", new AssetDto { AssetId = asset.AssetId, AssetType = asset.Kind, QuoteCurrency = currency, QuantityFactor = 1m, PriceFactor = 1m }));
        rows.Add(asset.Kind == AssetType.Fund
            ? InsertRow("Fund", new FundDto { AssetId = asset.AssetId, FundType = FundType.ExchangeTradedFund })
            : InsertRow("Equity", new EquityDto { AssetId = asset.AssetId, EquityType = EquityType.CommonStock }));
        rows.Add(InsertRow("Symbol", new SymbolDto { Scheme = SymbolScheme.Ticker, Code = ticker, Currency = currency, NodeId = asset.AssetId }));
        return asset;
    }

    /// <summary>
    /// The household's Play Money cash: the one it has, or the rows for it (its node, asset, cash row and currency symbol)
    /// under Play Money's fixed ID (<see cref="CurrencyAssets"/>).  Play Money is a currency like any other: worth nothing in
    /// dollars, at the published rate of zero.  Every household has it since model 1.2's migration; a new one gets it here.
    /// </summary>
    internal static Guid PlayMoneyCash(List<LedgerScriptOperation> rows, NewPortfolioContext context, Func<Guid> newKey)
    {
        if (context.PlayMoneyId is { } existing)
        {
            return existing;
        }

        var cashId = CurrencyAssets.PlayMoneyId;
        if (rows.Any(row => row.Table == "Node" && row.Row is { } written && written.TryGetProperty("nodeId", out var id) && id.GetGuid() == cashId))
        {
            return cashId;   // already added in this batch
        }

        rows.Add(InsertRow("Node", new NodeDto { NodeId = cashId, DisplayName = Currencies.PlayMoney, FullName = "Play Money Dollar", NodeStatus = NodeStatus.Active, NodeType = NodeType.Asset }));
        rows.Add(InsertRow("Asset", new AssetDto { AssetId = cashId, AssetType = AssetType.Cash, QuoteCurrency = Currencies.PlayMoney, QuantityFactor = 1m, PriceFactor = 1m }));
        rows.Add(InsertRow("Cash", new CashDto { AssetId = cashId, CashType = CashType.Currency, CurrencyCode = Currencies.PlayMoney }));
        rows.Add(InsertRow("Symbol", new SymbolDto { Scheme = SymbolScheme.Currency, Code = Currencies.PlayMoney, Currency = Currencies.PlayMoney, NodeId = cashId }));
        return cashId;
    }

    /// <summary>Whether a ticker is written as the ledger takes one.</summary>
    internal static bool IsTicker(string ticker) => TickerPattern().IsMatch(ticker);

    /// <summary>The next Play Money account number: PAPER- and six digits, after the highest the household has.</summary>
    internal static string NextAccountNumber(IReadOnlySet<string> taken)
    {
        var highest = taken
            .Select(code => PaperNumber().Match(code))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(100_000)
            .Max();
        var next = (highest / 10 * 10) + 10;
        while (taken.Contains($"PAPER-{next}"))
        {
            next += 10;
        }

        return $"PAPER-{next}";
    }

    internal static string Clip(string text, int length) => text.Length <= length ? text : text[..length];

    [GeneratedRegex("^[A-Z0-9][A-Z0-9.\\-]{0,9}$")]
    private static partial Regex TickerPattern();

    [GeneratedRegex("^PAPER-(\\d{6})$", RegexOptions.IgnoreCase)]
    private static partial Regex PaperNumber();
}
