// <copyright file="LedgerProjection.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;
using AtlasLedger.Model.Replica;

/// <summary>
/// The pages' view model, as a query over the person's Replica: the rows the ledger keeps (accounts, positions, prices,
/// rates, flows, daily values, statistics) named and valued for the pages.  The ledger sends quantities and prices, not
/// market values: values are multiplied here, with the server's own formula (<see cref="Valuation"/>).  Every account and
/// portfolio is valued in each currency the tenant has (<c>currency-design.md</c>): an account at first in the currency of
/// its cash, a portfolio in its base currency, each holding converted at the latest published rate.
/// </summary>
public static class LedgerProjection
{
    /// <summary>
    /// Every tenant's accounts, tenant by tenant, each read under its partition's lock so a view never shows half a
    /// commit.
    /// </summary>
    /// <param name="tenantIds">The person's tenants, as the ledger lists them.</param>
    /// <param name="replica">The Replica that holds them.</param>
    /// <param name="myUserIds">The person's own user key in each tenant, as the ledger told them: what their favorites are
    /// keyed by.  A tenant missing here shows no favorites.</param>
    public static LedgerView Project(IReadOnlyList<Guid> tenantIds, AtlasLedger.Model.Ledger replica, IReadOnlyDictionary<Guid, Guid>? myUserIds = null)
    {
        myUserIds ??= new Dictionary<Guid, Guid>();
        var favorites = new List<StarredView>();
        var charts = new List<ChartView>();
        var alerts = new List<AlertView>();
        var accounts = new List<AccountView>();
        var portfolios = new List<PortfolioView>();
        var unfiled = new List<AccountView>();
        DateTimeOffset? asOf = null;
        foreach (var tenantId in tenantIds)
        {
            if (replica.FindPartition(tenantId) is not { } partition)
            {
                continue;
            }

            lock (partition.SyncRoot)
            {
                // The currencies its figures can be shown in: every currency it holds cash in, every base currency chosen, and
                // dollars.
                var currencies = partition.Assets.Where(asset => asset.AssetType == AssetType.Cash).Select(asset => asset.QuoteCurrency)
                    .Concat(partition.Portfolios.Select(portfolio => portfolio.BaseCurrency ?? Currencies.Dollar))
                    .Append(Currencies.Dollar)
                    .Where(currency => !string.IsNullOrEmpty(currency))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                var starred = myUserIds.TryGetValue(tenantId, out var me)
                    ? partition.Favorites.Where(favorite => favorite.UserId == me).OrderBy(favorite => favorite.Position).Select(favorite => favorite.NodeId).ToArray()
                    : [];
                var views = partition.Accounts.OrderBy(account => account.AccountId).Select(account => Project(account, partition, currencies, starred.Contains(account.AccountId))).ToArray();
                accounts.AddRange(views);
                var byId = views.ToDictionary(view => view.AccountId);

                // The household is the root and is never shown: the tree starts at its portfolios.  A portfolio outside the
                // tree is shown at the top too, so nothing disappears.
                var top = partition.Nodes
                    .Where(node => node.NodeType == NodeType.Household && node.NodeStatus == NodeStatus.Active)
                    .SelectMany(household => Children(household))
                    .Concat(partition.Portfolios.Select(portfolio => portfolio.Node).Where(node => node.EdgeByChild is null).OrderBy(node => node.DisplayName, StringComparer.CurrentCulture))
                    .Where(node => node.NodeType == NodeType.Portfolio && node.NodeStatus == NodeStatus.Active);
                var tops = top.Select(node => ProjectPortfolio(node, byId, [], starred, currencies)).ToArray();
                portfolios.AddRange(tops);
                var all = tops.SelectMany(Flatten).ToDictionary(portfolio => portfolio.PortfolioId);

                // Its charts: those at the top level (in the household, or in no portfolio), and every chart for the stars.
                var allCharts = partition.Nodes.Where(node => node.NodeType == NodeType.Chart && node.NodeStatus == NodeStatus.Active).ToDictionary(node => node.NodeId, node => ChartOf(node, starred));
                charts.AddRange(partition.Nodes
                    .Where(node => node.NodeType == NodeType.Household && node.NodeStatus == NodeStatus.Active)
                    .SelectMany(Children)
                    .Concat(partition.Nodes.Where(node => node.NodeType == NodeType.Chart && node.EdgeByChild is null).OrderBy(node => node.DisplayName, StringComparer.CurrentCulture))
                    .Where(node => allCharts.ContainsKey(node.NodeId))
                    .Select(node => allCharts[node.NodeId]));
                foreach (var nodeId in starred)
                {
                    if (all.TryGetValue(nodeId, out var portfolio))
                    {
                        favorites.Add(new StarredView(nodeId, portfolio.Name, Portfolio: portfolio));
                    }
                    else if (byId.TryGetValue(nodeId, out var account) && partition.FindNode(nodeId) is { NodeStatus: NodeStatus.Active })
                    {
                        favorites.Add(new StarredView(nodeId, account.Name, Account: account));
                    }
                    else if (allCharts.TryGetValue(nodeId, out var chart))
                    {
                        favorites.Add(new StarredView(nodeId, chart.Name, Chart: chart));
                    }
                }

                // Its errors and warnings (founder, November 28: cleared before the statistics are looked at), each named by
                // what it's about and opening its page.
                var settings = partition.UserSettings.Where(setting => setting.UserId == me).ToDictionary(setting => setting.Name, setting => setting.Value, StringComparer.Ordinal);
                foreach (var alert in partition.Alerts)
                {
                    var (subject, href) = alert.Node switch
                    {
                        { NodeType: NodeType.Account } node when byId.TryGetValue(node.NodeId, out var account) => (account.Name + (account.Number is { } number ? $" {number}" : string.Empty), $"accounts/{node.NodeId}"),
                        { NodeType: NodeType.Portfolio } node => (NameOf(node), $"portfolios/{node.NodeId}"),
                        { NodeType: NodeType.Chart } node => (NameOf(node), $"charts/{node.NodeId}"),
                        { NodeType: NodeType.Asset } node => (SymbolOf(node), (string?)null),
                        var node => (NameOf(node), (string?)null),
                    };
                    if (alert.Node.NodeStatus == NodeStatus.Active || alert.Node.NodeType == NodeType.Asset)
                    {
                        alerts.Add(new AlertView(alert.AlertId, alert.Severity, alert.Message, subject, href, alert.Detail, alert.NodeId, alert.RowVersion, settings.GetValueOrDefault(AlertView.ClearedSettingOf(alert.AlertId)) == AlertView.ClearedValueOf(alert.RowVersion)));
                    }
                }

                unfiled.AddRange(partition.Accounts
                    .Where(account => account.Node.NodeStatus == NodeStatus.Active && account.Node.EdgeByChild?.Parent is not { NodeType: NodeType.Portfolio, NodeStatus: NodeStatus.Active })
                    .Select(account => byId[account.AccountId]));
                foreach (var price in partition.EffectivePrices)
                {
                    asOf = asOf is null || price.AsOf > asOf ? price.AsOf : asOf;
                }
            }
        }

        return new LedgerView(tenantIds, asOf, accounts, portfolios, unfiled, favorites, charts, [.. alerts.OrderBy(alert => alert.Rank).ThenBy(alert => alert.Subject, StringComparer.CurrentCulture).ThenBy(alert => alert.Message, StringComparer.CurrentCulture)]);
    }

    /// <summary>A chart, wherever it is in the person's tree.</summary>
    public static ChartView? FindChart(LedgerView? view, Guid chartId) =>
        view?.TopCharts.Concat(view.Portfolios.SelectMany(Flatten).SelectMany(portfolio => portfolio.Charts ?? [])).FirstOrDefault(chart => chart.ChartId == chartId);

    /// <summary>A portfolio and every portfolio in it, at any depth.</summary>
    public static IEnumerable<PortfolioView> Flatten(PortfolioView portfolio) => portfolio.Portfolios.SelectMany(Flatten).Prepend(portfolio);

    /// <summary>A portfolio, wherever it is in the person's tree.</summary>
    public static PortfolioView? FindPortfolio(LedgerView? view, Guid portfolioId) =>
        view?.Portfolios.SelectMany(Flatten).FirstOrDefault(portfolio => portfolio.PortfolioId == portfolioId);

    /// <summary>
    /// The portfolios above a portfolio or an account, from the top down, as links: the breadcrumb trail between the
    /// dashboard and the page (founder, November 27).  Empty at the top level, or when the view doesn't have it.
    /// </summary>
    public static IReadOnlyList<Crumb> TrailTo(LedgerView? view, Guid nodeId)
    {
        var path = new List<PortfolioView>();
        return view is not null && view.Portfolios.Any(portfolio => Find(portfolio, nodeId, path))
            ? [.. path.Select(portfolio => new Crumb(portfolio.Name, $"portfolios/{portfolio.PortfolioId}"))]
            : [];

        // Depth first: the path holds the portfolios above the node once found.
        static bool Find(PortfolioView portfolio, Guid nodeId, List<PortfolioView> path)
        {
            if (portfolio.PortfolioId == nodeId)
            {
                return true;
            }

            path.Add(portfolio);
            if (portfolio.Accounts.Any(account => account.AccountId == nodeId) || (portfolio.Charts ?? []).Any(chart => chart.ChartId == nodeId) || portfolio.Portfolios.Any(child => Find(child, nodeId, path)))
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
            return false;
        }
    }

    /// <summary>
    /// The nearest portfolio above a portfolio that has a model of its own: the one it is managed as when it has none (its
    /// name, for "As …" in "Managed as"); null when no portfolio above it has one.
    /// </summary>
    public static string? ParentManaging(LedgerView? view, Guid portfolioId)
    {
        var trail = TrailTo(view, portfolioId);
        for (var index = trail.Count - 1; index >= 0; index--)
        {
            var id = Guid.TryParse(trail[index].Href.AsSpan("portfolios/".Length), out var parsed) ? parsed : Guid.Empty;
            if (FindPortfolio(view, id) is { Model: { IsInherited: false } } parent)
            {
                return parent.Name;
            }
        }

        return null;
    }

    /// <summary>Every account in a portfolio, at any depth.</summary>
    public static IEnumerable<AccountView> AllAccounts(PortfolioView portfolio) => portfolio.Accounts.Concat(portfolio.Portfolios.SelectMany(AllAccounts));

    /// <summary>
    /// Holdings added up across accounts, security by security: the largest first, cash last.  A security's currency is part
    /// of its name, so SPY at the Play Money broker and SPY at Schwab are two lines.  Cash is a line for each account it is
    /// in, named by the account (checking's cash and the card's balance are two lines, never netted into one).
    /// </summary>
    public static HoldingView[] AddUp(IEnumerable<HoldingView> holdings)
    {
        var lines = holdings
            .GroupBy(holding => (holding.Symbol, holding.SecurityCurrency, holding.IsCash, Account: holding.IsCash ? CashAccountOf(holding) : null))
            .Select(group =>
            {
                var first = group.First();
                decimal? value = group.Any(holding => holding.MarketValue is null) ? null : group.Sum(holding => holding.MarketValue!.Value);
                IReadOnlyList<HoldingShare>? accounts = group.Any(holding => holding.Accounts is not null) ? SharesOf(group) : null;
                var failedTrades = group.SelectMany(holding => holding.FailedTrades ?? []).Distinct().ToArray();
                var trades = group.SelectMany(holding => holding.Trades ?? []).ToArray();
                return first with
                {
                    Quantity = group.Sum(holding => holding.Quantity),
                    MarketValue = value,
                    TargetWeight = null,
                    Accounts = accounts,
                    Status = group.Max(holding => holding.Status),
                    FailedTrades = failedTrades.Length == 0 ? null : failedTrades,
                    Pending = group.Sum(holding => holding.Pending),
                    Trades = trades.Length == 0 ? null : trades,
                };
            })
            .ToArray();
        var gross = Gross(lines.Select(line => line.MarketValue));
        return lines
            .Select(line => line with { Weight = WeightOf(line.MarketValue, gross) })
            .OrderBy(holding => holding.IsCash)
            .ThenByDescending(holding => holding.MarketValue ?? 0m)
            .ThenBy(holding => holding.Symbol, StringComparer.Ordinal)
            .ThenBy(holding => holding.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Each account's part of a holding added up across lines, largest first.</summary>
    private static HoldingShare[] SharesOf(IEnumerable<HoldingView> holdings) =>
        holdings.SelectMany(holding => holding.Accounts ?? [])
            .GroupBy(share => share.AccountId)
            .Select(shares => shares.First() with { Quantity = shares.Sum(share => share.Quantity), Value = shares.Any(share => share.Value is null) ? null : shares.Sum(share => share.Value!.Value), Pending = shares.Sum(share => share.Pending) })
            .OrderByDescending(share => share.Value ?? 0m)
            .ToArray();

    /// <summary>
    /// Cash stays a line for each account it is held in (checking's dollars and a card's owed dollars don't net), keyed by
    /// the account; held in no account (a test's line), by its name.
    /// </summary>
    private static string CashAccountOf(HoldingView holding) => holding.Accounts is [var only] ? only.AccountId.ToString() : holding.Name;

    /// <summary>A node's children, in the household's order (position, then name).</summary>
    private static IEnumerable<Node> Children(Node node) =>
        node.EdgesByParent.OrderBy(edge => edge.Position).ThenBy(edge => edge.Child.DisplayName, StringComparer.CurrentCulture).Select(edge => edge.Child);

    private static PortfolioView ProjectPortfolio(Node node, IReadOnlyDictionary<Guid, AccountView> accounts, HashSet<Guid> seen, IReadOnlyCollection<Guid> starred, IReadOnlyList<string> currencies)
    {
        seen.Add(node.NodeId);
        var children = Children(node).Where(child => child.NodeStatus == NodeStatus.Active && !seen.Contains(child.NodeId)).ToArray();
        var portfolios = children.Where(child => child.NodeType == NodeType.Portfolio).Select(child => ProjectPortfolio(child, accounts, seen, starred, currencies)).ToArray();
        var direct = children.Where(child => child.NodeType == NodeType.Account && accounts.ContainsKey(child.NodeId)).Select(child => accounts[child.NodeId]).ToArray();
        var charts = children.Where(child => child.NodeType == NodeType.Chart).Select(child => ChartOf(child, starred)).ToArray();
        var all = direct.Concat(portfolios.SelectMany(AllAccounts)).ToArray();
        var governor = GoverningPortfolio(node, out var inherited);
        var model = governor?.Model?.Name;
        var modelView = governor is null ? null : ModelViewOf(governor, inherited);
        var restrictions = Lineage(node)
            .SelectMany(ancestor => (ancestor.Portfolio?.Restrictions ?? []).Select(restriction => new RestrictionView(restriction.Scheme, restriction.Code, ancestor.NodeId, ancestor.DisplayName, ancestor.NodeId != node.NodeId)))
            .DistinctBy(restriction => (restriction.Scheme, restriction.Code.ToUpperInvariant()))
            .OrderBy(restriction => restriction.Code, StringComparer.Ordinal)
            .ToArray();
        var restricted = restrictions.Select(restriction => restriction.Code).Distinct(StringComparer.Ordinal).ToArray();

        var baseCurrency = string.IsNullOrEmpty(node.Portfolio?.BaseCurrency) ? Currencies.Dollar : node.Portfolio!.BaseCurrency!;

        // Its primary broker's choices (founder, December 2): every brokerage account beneath it a model can trade.
        IReadOnlyList<AccountView> primaryChoices = all.Where(account => account.IsTradable).ToArray();

        // Its figures in each currency: every account in it, valued in that currency (a holding in a currency with a rate of
        // zero counts zero; one with no rate leaves the total unknown, never assumed).  Its structure is the same in each.
        var views = new Dictionary<string, PortfolioView>(StringComparer.Ordinal);
        PortfolioView Measure(string currency)
        {
            var counted = all.Select(account => account.In(currency)).ToArray();
            decimal? worth = counted.Any(account => account.MarketValue is null) ? null : counted.Sum(account => account.MarketValue!.Value);

            // The ledger writes a portfolio's statistics row before it has measured a close (no From, nothing paid in yet):
            // until it has one, there are no statistics to show.
            var statistics = node.Portfolio?.PortfolioStatistics.FirstOrDefault(statistic => statistic.Currency == currency) is { From: not null } measured ? measured : null;
            var performance = statistics is null ? null : new PerformanceView(statistics.From, statistics.Through, statistics.Returns, statistics.TotalReturn, statistics.AnnualizedReturn, statistics.Volatility, statistics.SharpeRatio, statistics.MaximumDrawdown, statistics.IsRanked);

            // Before its first measured close the books have no total yet: what its accounts have had paid in so far.
            return new PortfolioView(
                node.NodeId,
                string.IsNullOrWhiteSpace(node.DisplayName) ? "Portfolio" : node.DisplayName,
                worth,
                AddUp(counted.SelectMany(account => account.Holdings.Select(holding => holding with { Accounts = [new HoldingShare(account.AccountId, account.Name, holding.Quantity, holding.MarketValue, holding.Pending)] }))),
                performance,
                statistics?.NetFlows ?? counted.Sum(account => account.NetContributions),
                portfolios,
                direct,
                starred.Contains(node.NodeId),
                node.Portfolio?.PortfolioDays.Where(day => day.Currency == currency).OrderBy(day => day.Date).Select(day => new DayView(day.Date, day.Value, day.Flow, day.Return)).ToArray() ?? [],
                model,
                inherited,
                restricted,
                DescriptionOf(node),
                currency,
                baseCurrency,
                views,
                node.Portfolio?.PrimaryAccountId,
                primaryChoices,
                modelView,
                restrictions,
                charts);
        }

        foreach (var currency in currencies.Append(baseCurrency).Distinct(StringComparer.Ordinal))
        {
            views[currency] = Measure(currency);
        }

        return views[baseCurrency];
    }

    /// <summary>A chart: its name and its members, in their order (only those still active).</summary>
    private static ChartView ChartOf(Node node, IReadOnlyCollection<Guid> starred) =>
        new(
            node.NodeId,
            string.IsNullOrWhiteSpace(node.DisplayName) ? "Chart" : node.DisplayName,
            [.. node.ChartMembersByChart.Where(member => member.Member is { NodeType: NodeType.Portfolio, NodeStatus: NodeStatus.Active }).OrderBy(member => member.Position).ThenBy(member => member.NodeId).Select(member => member.NodeId)],
            starred.Contains(node.NodeId),
            DescriptionOf(node),
            node.Chart?.Period ?? Charts.DefaultPeriod);

    /// <summary>A node and its parents, nearest first, stopping before a loop comes round.</summary>
    private static IEnumerable<Node> Lineage(Node node)
    {
        var seen = new HashSet<Guid>();
        for (var current = node; current is not null && seen.Add(current.NodeId); current = current.EdgeByChild?.Parent)
        {
            yield return current;
        }
    }

    /// <summary>
    /// The portfolio whose model governs a portfolio: itself, or the nearest active parent with a model.  Its model, its
    /// thermostat and its reserve asset are the ones in force (founder, December 8: the reserve and the thermostat are the
    /// portfolio's).
    /// </summary>
    private static Portfolio? GoverningPortfolio(Node node, out bool inherited)
    {
        inherited = false;
        foreach (var current in Lineage(node))
        {
            if (current.Portfolio is { Model: not null } portfolio && current.NodeStatus == NodeStatus.Active)
            {
                inherited = current.NodeId != node.NodeId;
                return portfolio;
            }
        }

        return null;
    }

    /// <summary>
    /// A portfolio's model, as the "Managed as" pane shows it: its kind, its cash rule, and its fixed weights, largest first;
    /// for a personal index the portfolio's thermostat and reserve asset (none: its broker's cash).
    /// </summary>
    private static ModelView ModelViewOf(Portfolio portfolio, bool inherited) => ModelViewOf(portfolio.Model!, portfolio, inherited);

    private static ModelView ModelViewOf(Model model, Portfolio portfolio, bool inherited) =>
        new(
            model.Name,
            model.ModelKind,
            model.CashRule,
            model.IndexModel?.VolatilityTarget,
            model.IndexModel?.Companies,
            [
                .. model.Weights
                .Select(weight => new ModelLineView(SymbolOf(weight.Asset.Node), weight.Asset.QuoteCurrency, AssetClasses.Of(weight.Asset.AssetType), weight.Fraction, weight.AssetId, weight.RowVersion))
                .OrderByDescending(line => line.Fraction ?? -1m)
                .ThenBy(line => line.Symbol, StringComparer.Ordinal),
            ],
            inherited,
            model.ModelId,
            [.. portfolio.PortfolioThermostats.OrderBy(thermostat => thermostat.Currency, StringComparer.Ordinal).Select(thermostat => new ThermostatView(thermostat.Currency, thermostat.InvestedShare, thermostat.Volatility, thermostat.Through, thermostat.Reason, thermostat.ReserveVolatility))],
            portfolio.Asset is { } reserve ? ChoiceOf(reserve) : null,
            model.Band,
            model.RebalanceDay,
            model.IndexModel?.IndexCode);

    /// <summary>An asset as a reserve-asset choice: its symbol and name.</summary>
    private static ReserveChoice ChoiceOf(Asset asset) =>
        new(asset.AssetId, SymbolOf(asset.Node), asset.Node.FullName is { Length: > 0 } full ? full : asset.Node.DisplayName, asset.QuoteCurrency, asset.AssetType == AssetType.Cash);

    /// <summary>
    /// What weights are measured against: the sum of the lines' values regardless of sign, so what is owed (a card's balance)
    /// takes its share beside what is held, and the shares add up to 100% (checking $25,000 and a card owing $18,500: 57% and
    /// 43%).  Unknown when any value is.
    /// </summary>
    private static decimal? Gross(IEnumerable<decimal?> values)
    {
        var list = values.ToArray();
        return list.Any(value => value is null) ? null : list.Sum(value => Math.Abs(value!.Value));
    }

    /// <summary>A line's share of the gross: its value regardless of sign, over the gross; none when there's nothing.</summary>
    private static decimal? WeightOf(decimal? value, decimal? gross) => value is { } amount && gross is > 0m ? Math.Abs(amount) / gross.Value : null;

    private static AccountView Project(Account account, LedgerPartition partition, IReadOnlyList<string> currencies, bool isFavorite = false)
    {
        // An account has no currency (model-rules.md): it opens in the base currency of the portfolio it sits in, and what it
        // holds in each currency is kept in its own books by the ledger, never converted there.
        var positions = account.Positions.ToArray();
        var home = account.Node.EdgeByChild?.Parent?.Portfolio?.BaseCurrency is { Length: > 0 } chosen ? chosen : Currencies.Dollar;
        var flows = account.AccountFlows.ToArray();
        var books = account.AccountStatistics.ToArray();
        var daysByCurrency = account.AccountDays.GroupBy(day => day.Currency, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.OrderBy(day => day.Date).ToArray(), StringComparer.Ordinal);
        var governor = GoverningPortfolio(account);
        var model = governor?.Model;

        // A model's weight names a security: a fraction of what the whole portfolio holds in that security's currency.  The
        // cash it keeps in a currency is what its weights in that currency leave over.
        // A line with no weight is in the model with no target (held as it is); a currency's own line names its currency.
        // Every model's weights are shares of the whole portfolio (founder, December 11): the ledger writes a personal index's
        // with the thermostat's share in them, and its reserve asset holds the rest of that currency's pool.
        var reserveAsset = model?.IndexModel is not null && governor!.Asset is { AssetType: not AssetType.Cash } held ? held : null;
        var targets = model?.Weights.Where(weight => weight.Asset.AssetType != AssetType.Cash && weight.Fraction is not null && weight.AssetId != reserveAsset?.AssetId).ToDictionary(weight => weight.AssetId, weight => weight.Fraction!.Value) ?? [];
        if (reserveAsset is not null)
        {
            var invested = targets.Where(pair => model!.Weights.First(weight => weight.AssetId == pair.Key).Asset.QuoteCurrency == reserveAsset.QuoteCurrency).Sum(pair => pair.Value);
            targets[reserveAsset.AssetId] = Math.Max(0m, 1m - invested);
        }

        var namedCurrencies = model?.Weights.GroupBy(weight => weight.Asset.QuoteCurrency, StringComparer.Ordinal).ToDictionary(group => group.Key, group => Math.Max(group.Where(weight => weight.Asset.AssetType == AssetType.Cash).Select(weight => weight.Fraction ?? 0m).DefaultIfEmpty(0m).Max(), Math.Max(0m, 1m - group.Where(weight => weight.Asset.AssetType != AssetType.Cash && weight.AssetId != reserveAsset?.AssetId).Sum(weight => weight.Fraction ?? 0m))), StringComparer.Ordinal) ?? [];
        if (reserveAsset is not null)
        {
            // The reserve asset takes what the stocks leave: the currency's own cash keeps only its minimum.
            namedCurrencies[reserveAsset.QuoteCurrency] = model!.Weights.Where(weight => weight.Asset.AssetType == AssetType.Cash && weight.Asset.QuoteCurrency == reserveAsset.QuoteCurrency).Select(weight => weight.Fraction ?? 0m).DefaultIfEmpty(0m).Max();
        }

        var institution = account.Institution;
        var views = new Dictionary<string, AccountView>(StringComparer.Ordinal);

        // Where each holding is going (founder, December 11: the Shares, Value and Current columns show positions and every
        // allocation together, from Commit Changes on, not only from the run): what the day's decided trades will still buy or
        // sell (state-machine design §15), one stored row per pair, its asset leg signed by its side, its settlement leg that
        // quantity at the price it was decided at, the other way; and for an asset the run hasn't decided yet, the
        // allocation the rules hold now, its settlement leg at the asset's price now.  Each leg carries its status to its line.
        // A trade that failed buys and sells nothing more: its line stays, for its symbol and its menu, with only what is held.
        var pending = new Dictionary<Guid, decimal>();
        var trades = new Dictionary<Guid, List<TradeView>>();
        var statuses = new Dictionary<Guid, HoldingStatus>();
        var failed = new Dictionary<Guid, List<Guid>>();
        foreach (var stored in partition.TradeAllocations.Where(stored => stored.AccountId == account.AccountId))
        {
            var remaining = (stored.Side == OrderSide.Buy ? 1m : -1m) * (stored.Status == TradeAllocationStatus.Failed ? 0m : Math.Max(0m, stored.Quantity - stored.Filled));
            pending[stored.AssetId] = pending.GetValueOrDefault(stored.AssetId) + remaining;
            pending[stored.SettlementAssetId] = pending.GetValueOrDefault(stored.SettlementAssetId) - (remaining * stored.Price);
            (trades.TryGetValue(stored.AssetId, out var stockTrades) ? stockTrades : trades[stored.AssetId] = []).Add(new TradeView(account.AccountId, stored.Side, stored.Quantity, stored.Filled, stored.Price, stored.TradingDay, stored.Status, stored.TradeAllocationId));
            var status = StatusOf(stored.Status);
            foreach (var assetId in new[] { stored.AssetId, stored.SettlementAssetId })
            {
                statuses[assetId] = statuses.TryGetValue(assetId, out var known) && known > status ? known : status;
                if (stored.Status == TradeAllocationStatus.Failed)
                {
                    (failed.TryGetValue(assetId, out var ids) ? ids : failed[assetId] = []).Add(stored.TradeAllocationId);
                }
            }
        }

        var decided = partition.TradeAllocations.Where(stored => stored.AccountId == account.AccountId).Select(stored => stored.AssetId).ToHashSet();
        foreach (var open in partition.OpenAllocations.Where(open => open.AccountId == account.AccountId && !decided.Contains(open.AssetId)))
        {
            var quantity = (open.Side == OrderSide.Buy ? 1m : -1m) * open.Quantity;
            pending[open.AssetId] = pending.GetValueOrDefault(open.AssetId) + quantity;
            (trades.TryGetValue(open.AssetId, out var planned) ? planned : trades[open.AssetId] = []).Add(new TradeView(account.AccountId, open.Side, open.Quantity, 0m, null, null, null, null));
            if (partition.FindAsset(open.AssetId) is { EffectivePrice: { } price } asset)
            {
                pending[open.SettlementAssetId] = pending.GetValueOrDefault(open.SettlementAssetId) - (quantity * asset.QuantityFactor * price.Price * asset.PriceFactor);
            }

            foreach (var assetId in new[] { open.AssetId, open.SettlementAssetId })
            {
                statuses.TryAdd(assetId, HoldingStatus.OutOfBalance);
            }
        }

        // Held, and what isn't held yet but a decided trade buys.
        var lines = positions.Select(position => (position.Asset, Quantity: position.Quantity + pending.GetValueOrDefault(position.AssetId)))
            .Concat(pending.Keys.Where(assetId => positions.All(position => position.AssetId != assetId)).Select(partition.FindAsset).OfType<Asset>().Select(asset => (Asset: asset, Quantity: pending[asset.AssetId])))
            .ToArray();

        // What its broker offers a personal index as a reserve asset (founder, December 7, 2026): its cash, then its listings.
        IReadOnlyList<ReserveChoice> offers = institution is null || account.AccountType != AccountType.Brokerage || account.IsReadOnly
            ? []
            : [ChoiceOf(institution.Asset), .. institution.Listings.Select(listing => ChoiceOf(listing.Asset)).OrderBy(choice => choice.Symbol, StringComparer.Ordinal)];

        AccountView Measure(string currency)
        {
            var valued = lines.Select(line => (line.Asset, line.Quantity, Rate: Rate(line.Asset.QuoteCurrency, currency, partition), Value: MarketValue(line.Asset, line.Quantity, currency, partition))).ToArray();
            decimal? worth = valued.Any(item => item.Value is null) ? null : valued.Sum(item => item.Value!.Value);
            var gross = Gross(valued.Select(item => item.Value));

            // Paid in and history are kept per currency; another currency's books convert only at a rate that holds on every
            // day (Play Money's 0) until daily rates are kept.  So in a currency, the account's history is its books in that
            // currency, provided every other currency it holds converts at 0; otherwise unknown.
            var otherBooks = flows.Select(flow => flow.Currency).Concat(daysByCurrency.Keys).Concat(lines.Select(line => line.Asset.QuoteCurrency)).Where(other => other != currency).Distinct(StringComparer.Ordinal).ToArray();
            var isKnown = otherBooks.All(other => HistoryRate(other, currency, partition) == 0m);
            var contributions = flows.Where(flow => flow.Currency == currency).Sum(flow => flow.NetContributions);
            var statistics = isKnown ? books.FirstOrDefault(book => book.Currency == currency) : null;
            var performance = statistics is null ? null : new PerformanceView(statistics.From, statistics.Through, statistics.Returns, statistics.TotalReturn, statistics.AnnualizedReturn, statistics.Volatility, statistics.SharpeRatio, statistics.MaximumDrawdown, statistics.IsRanked);
            var holdings = valued
                .OrderBy(item => item.Asset.AssetType == AssetType.Cash)
                .ThenByDescending(item => item.Value ?? 0m)
                .ThenBy(item => item.Asset.AssetId)
                .Select(item =>
                {
                    var asset = item.Asset;
                    var node = asset.Node;
                    var isCash = asset.AssetType == AssetType.Cash;
                    decimal? target = model is null || !namedCurrencies.TryGetValue(asset.QuoteCurrency, out var leftOver)
                        ? null
                        : isCash ? leftOver : targets.GetValueOrDefault(asset.AssetId);
                    return new HoldingView(
                        NameOf(node),
                        SymbolOf(node),
                        string.IsNullOrWhiteSpace(node.FullName) ? null : node.FullName,
                        item.Quantity,
                        asset.EffectivePrice?.Price,
                        item.Value,
                        WeightOf(item.Value, gross),
                        target,
                        isCash,
                        asset.QuoteCurrency,
                        item.Rate,
                        AssetClasses.Of(asset.AssetType),
                        Status: statuses.TryGetValue(asset.AssetId, out var status) ? status : null,
                        FailedTrades: failed.TryGetValue(asset.AssetId, out var ids) ? ids : null,
                        Pending: pending.GetValueOrDefault(asset.AssetId),
                        Trades: trades.TryGetValue(asset.AssetId, out var its) ? its : null);
                })
                .ToArray();
            var days = isKnown && daysByCurrency.TryGetValue(currency, out var kept)
                ? kept.Select(day => new DayView(day.Date, day.Value, day.Flow, day.Return)).ToArray()
                : [];
            return new AccountView(
                account.AccountId,
                string.IsNullOrWhiteSpace(account.Node.DisplayName) ? "Account" : account.Node.DisplayName,
                account.AccountType.ToString(),
                institution?.Name ?? string.Empty,
                account.ExternalAccountId is { Length: > 0 } external ? "••" + external[Math.Max(0, external.Length - 4)..] : null,
                worth,
                valued.Where(item => item.Asset.AssetType == AssetType.Cash).Sum(item => item.Value ?? 0m),
                contributions,
                isKnown ? worth - contributions : null,
                model?.Name,
                holdings,
                performance,
                days,
                DescriptionOf(account.Node),
                institution?.Source == EventSource.Simulator,
                currency,
                home,
                views,
                account.AccountType == AccountType.Brokerage && !account.IsReadOnly,
                isFavorite,
                offers);
        }

        foreach (var currency in currencies.Append(home).Distinct(StringComparer.Ordinal))
        {
            views[currency] = Measure(currency);
        }

        return views[home];
    }

    /// <summary>A node's description, when it has one.</summary>
    private static string? DescriptionOf(Node node) => string.IsNullOrWhiteSpace(node.Description) ? null : node.Description.Trim();

    /// <summary>
    /// A holding's value in a currency, or null without a price or a rate: a value is never assumed.  At a published rate of
    /// zero (Play Money in dollars) it is zero.
    /// </summary>
    private static decimal? MarketValue(Asset asset, decimal quantity, string currency, LedgerPartition partition) =>
        asset.EffectivePrice is { } price && Rate(asset.QuoteCurrency, currency, partition) is { } rate
            ? Valuation.MarketValue(quantity, asset.QuantityFactor, price.Price, asset.PriceFactor, rate)
            : null;

    /// <summary>A stored trade's status as its line's symbol: decided and not yet at the broker is still out of balance.</summary>
    private static HoldingStatus StatusOf(TradeAllocationStatus status) => status switch
    {
        TradeAllocationStatus.Failed => HoldingStatus.Error,
        TradeAllocationStatus.Executing => HoldingStatus.Executing,
        _ => HoldingStatus.OutOfBalance,
    };

    /// <summary>The latest rate from one currency to another: 1 within a currency, otherwise as published, never inverted or chained.</summary>
    private static decimal? Rate(string from, string to, LedgerPartition partition) =>
        from == to ? 1m : partition.FindCurrencyRate(from, to)?.Rate;

    /// <summary>
    /// The rate to convert history at: one that holds on every day (1 within a currency, or a published 0), otherwise none
    /// until daily rates are kept.
    /// </summary>
    private static decimal? HistoryRate(string from, string to, LedgerPartition partition) =>
        Rate(from, to, partition) is { } rate && rate is 0m or 1m ? rate : null;

    /// <summary>What the page calls a holding: its ticker, or its currency's code (a currency is an asset like any other).</summary>
    private static string NameOf(Node node) =>
        node.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker).Select(symbol => symbol.Code).Order(StringComparer.Ordinal).FirstOrDefault()
        ?? node.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Currency).Select(symbol => symbol.Code).Order(StringComparer.Ordinal).FirstOrDefault()
        ?? (string.IsNullOrWhiteSpace(node.DisplayName) ? node.NodeId.ToString()[..8] : node.DisplayName);

    /// <summary>Its ticker or currency code, which also names its picture.</summary>
    private static string SymbolOf(Node node) =>
        node.Symbols.Where(symbol => symbol.Scheme is SymbolScheme.Ticker or SymbolScheme.Currency).OrderBy(symbol => symbol.Scheme != SymbolScheme.Ticker).ThenBy(symbol => symbol.Code, StringComparer.Ordinal).Select(symbol => symbol.Code).FirstOrDefault()
        ?? NameOf(node);

    /// <summary>
    /// The model that governs an account, as the ledger decides it: its portfolio's, or else the nearest parent
    /// portfolio's that has one.  Closed portfolios govern nothing; a loop in the tree governs nothing.
    /// </summary>
    private static Portfolio? GoverningPortfolio(Account account)
    {
        var seen = new HashSet<Guid> { account.AccountId };
        for (var parent = account.Node.EdgeByChild?.Parent; parent is not null && seen.Add(parent.NodeId); parent = parent.EdgeByChild?.Parent)
        {
            if (parent.Portfolio is { Model: not null } portfolio && parent.NodeStatus == NodeStatus.Active)
            {
                return portfolio;
            }
        }

        return null;
    }
}
