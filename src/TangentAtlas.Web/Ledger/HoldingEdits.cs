// <copyright file="HoldingEdits.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;

/// <summary>
/// Turns the holdings a person wants into what the ledger is asked for, for a Play Money account: rows for any ticker new
/// to the household, and the quantities and cash the account should have.  The ledger works out the events that takes.
/// Nothing is sent for a holding that doesn't change.
/// </summary>
public static class HoldingEdits
{
    /// <summary>The most decimal places a quantity of shares can have.</summary>
    public const int QuantityPlaces = 6;

    /// <summary>The most shares, or cash, a holding can have.</summary>
    public const decimal MaximumQuantity = 1_000_000_000m;

    /// <summary>
    /// Reads what editing an account's holdings needs from the tenant of the person's Replica that holds it, under its
    /// lock; null if the account isn't there.
    /// </summary>
    public static HoldingsEditContext? ContextOf(LedgerPartition partition, Guid tenantId, Guid accountId)
    {
        ArgumentNullException.ThrowIfNull(partition);
        lock (partition.SyncRoot)
        {
            if (partition.FindAccount(accountId) is not { } account)
            {
                return null;
            }

            // The currency comes from the broker, not the account (an account has no currency): the Play Money broker deals
            // in Play Money, so what is entered here is PMD cash and PMD listings.  Only Play Money accounts are entered by hand.
            var isPlayMoney = account.Institution?.Source == EventSource.Simulator;
            var currency = Currencies.PlayMoney;
            var tickers = new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase);
            var listings = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var symbol in partition.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker).OrderBy(symbol => symbol.Currency != currency))
            {
                if (partition.FindAsset(symbol.NodeId) is { } asset)
                {
                    tickers.TryAdd(symbol.Code, (asset.AssetId, asset.AssetType));
                    if (symbol.Currency == currency)
                    {
                        listings[symbol.Code] = asset.AssetId;
                    }
                }
            }

            var holdings = account.Positions
                .Where(position => position.AssetType != AssetType.Cash && position.Quantity != 0m)
                .Select(position => new EditableHolding(
                    position.AssetId,
                    position.Asset.Node.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker).Select(symbol => symbol.Code).Order(StringComparer.Ordinal).FirstOrDefault() ?? position.Asset.Node.DisplayName,
                    position.AssetType,
                    position.Quantity,
                    position.Asset.EffectivePrice?.Price))
                .OrderBy(holding => holding.Symbol, StringComparer.Ordinal)
                .ToArray();
            var cashId = partition.FindSymbol(SymbolScheme.Currency, currency, currency)?.NodeId;
            var cash = account.Positions.Where(position => position.AssetId == cashId).Sum(position => position.Quantity);
            var governed = false;
            var seen = new HashSet<Guid> { account.AccountId };
            for (var parent = account.Node.EdgeByChild?.Parent; parent is not null && seen.Add(parent.NodeId); parent = parent.EdgeByChild?.Parent)
            {
                if (parent.Portfolio is { Model: not null } && parent.NodeStatus == NodeStatus.Active)
                {
                    governed = true;
                    break;
                }
            }

            return new HoldingsEditContext(
                tenantId,
                accountId,
                isPlayMoney,
                account.IsReadOnly,
                holdings,
                cash,
                tickers,
                cashId,
                governed && !account.IsReadOnly && account.AccountType == AccountType.Brokerage,
                currency,
                listings);
        }
    }

    /// <summary>What is wrong with a plan, in the person's words; empty when it can be written.</summary>
    public static IReadOnlyList<string> Problems(HoldingsEditPlan plan, HoldingsEditContext context)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        var problems = new List<string>();
        if (!context.IsPlayMoney)
        {
            problems.Add("Only a Play Money account's holdings are entered by hand: the others come from their institution.");
            return problems;
        }

        if (context.IsReadOnly && plan.Holdings.Any(holding => holding.Quantity != 0m))
        {
            problems.Add("This account holds only cash: its balance.");
        }

        foreach (var holding in plan.Holdings)
        {
            var ticker = NewPortfolios.Normalize(holding.Ticker);
            if (!NewPortfolios.IsTicker(ticker))
            {
                problems.Add(ticker.Length == 0 ? "Every holding needs a ticker." : $"{ticker} isn't a ticker (letters, digits, a dot or a dash, up to ten).");
            }
            else if (context.Tickers.TryGetValue(ticker, out var known) && known.Kind == AssetType.Cash)
            {
                problems.Add($"{ticker} is cash: enter it as the account's cash.");
            }

            if (holding.Quantity < 0m || holding.Quantity > MaximumQuantity)
            {
                problems.Add($"{(ticker.Length == 0 ? "A holding" : ticker)}: shares from 0 to {MaximumQuantity.ToString("N0", CultureInfo.InvariantCulture)}.");
            }
            else if (decimal.Round(holding.Quantity, QuantityPlaces) != holding.Quantity)
            {
                problems.Add($"{ticker}: shares to at most {QuantityPlaces} decimal places.");
            }
        }

        foreach (var repeated in plan.Holdings.GroupBy(holding => NewPortfolios.Normalize(holding.Ticker), StringComparer.OrdinalIgnoreCase).Where(group => group.Key.Length > 0 && group.Count() > 1))
        {
            problems.Add($"{repeated.Key} is listed twice.");
        }

        if (Math.Abs(plan.Cash) > MaximumQuantity || decimal.Round(plan.Cash, 2) != plan.Cash)
        {
            problems.Add("Cash: to the cent, two places at most.");
        }
        else if (!context.IsReadOnly && plan.Cash < 0m)
        {
            problems.Add("A brokerage account's cash can't be below zero.");
        }

        if (context.CashId is null && context.Currency != Currencies.PlayMoney)
        {
            problems.Add($"Your household has no {Currencies.Name(context.Currency)} cash to hold. Ask us to set it up.");
        }

        return problems;
    }

    /// <summary>The writes for a plan with no problems.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="context">The account, as the person's Replica has it.</param>
    /// <param name="newKey">Makes a new key.</param>
    public static HoldingsEditWrite Build(HoldingsEditPlan plan, HoldingsEditContext context, Func<Guid> newKey)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problems(plan, context) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(plan));
        }

        var rows = new List<LedgerScriptOperation>();
        var wanted = plan.Holdings.ToDictionary(holding => NewPortfolios.Normalize(holding.Ticker), StringComparer.OrdinalIgnoreCase);
        var held = context.Holdings.ToDictionary(holding => holding.Symbol, StringComparer.OrdinalIgnoreCase);
        var changes = new List<HoldingQuantity>();

        // Every holding the account has: kept at a new quantity, or removed when left out.
        foreach (var holding in context.Holdings)
        {
            var quantity = wanted.TryGetValue(holding.Symbol, out var target) ? target.Quantity : 0m;
            if (quantity != holding.Quantity)
            {
                changes.Add(new HoldingQuantity(holding.AssetId, quantity));
            }
        }

        // Holdings it doesn't have yet, in its currency (the listing added if the household has none in it yet).
        foreach (var (ticker, target) in wanted.Where(pair => !held.ContainsKey(pair.Key) && pair.Value.Quantity > 0m))
        {
            var assetId = context.Listings?.TryGetValue(ticker, out var listed) == true
                ? listed
                : NewPortfolios.AddAsset(rows, ticker, context.Tickers.TryGetValue(ticker, out var known) ? known.Kind : target.Kind, newKey, context.Currency).AssetId;
            changes.Add(new HoldingQuantity(assetId, target.Quantity));
        }

        decimal? cash = plan.Cash != context.Cash ? plan.Cash : null;
        if (cash is not null && context.CashId is null)
        {
            // The household's first Play Money: its cash asset, for the ledger to find.
            NewPortfolios.PlayMoneyCash(rows, new NewPortfolioContext(context.TenantId, Guid.Empty, [], new Dictionary<Guid, int>(), context.Tickers, new HashSet<string>(), null, null, null, 0, []), newKey);
        }

        return new HoldingsEditWrite(new LedgerScript(rows), changes.Count == 0 && cash is null ? null : new HoldingsChangeRequest(newKey(), changes, cash));
    }
}
