using System.Globalization;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;

namespace TangentAtlas.Web.Ledger;

/// <summary>A holding of the account being edited, as the person's Replica has it.</summary>
/// <param name="Symbol">Its ticker.</param>
/// <param name="Price">Its latest price, if there is one.</param>
public sealed record EditableHolding(Guid AssetId, string Symbol, AssetType Kind, decimal Quantity, decimal? Price);

/// <summary>
/// What editing a Play Money account's holdings needs from the person's tenant: the account, its holdings and cash, and the
/// tickers the household already knows.
/// </summary>
/// <param name="IsPlayMoney">Whether the account is at the Play Money broker: only those are edited by hand.</param>
/// <param name="IsReadOnly">Whether it is read-only (checking, savings, a card, a loan): its cash is its balance.</param>
/// <param name="Cash">Its cash, in <paramref name="Currency"/> (negative for what is owed).</param>
/// <param name="Tickers">The tickers the household knows, and what each is (a fund or a stock): its listing in the
/// account's currency where there is one.</param>
/// <param name="CashId">The cash it holds, in its currency; null when the household has none yet (Play Money is added).</param>
/// <param name="IsGoverned">Whether a model governs it: the model trades it back at its next rebalance.</param>
/// <param name="Currency">The currency of the broker: Play Money at the Play Money broker.  Cash is entered in it, and a
/// security the household hasn't listed in it yet is added in it (PMD|SPY).</param>
/// <param name="Listings">The household's listings in that currency, by ticker.</param>
public sealed record HoldingsEditContext(
    Guid TenantId,
    Guid AccountId,
    bool IsPlayMoney,
    bool IsReadOnly,
    IReadOnlyList<EditableHolding> Holdings,
    decimal Cash,
    IReadOnlyDictionary<string, (Guid AssetId, AssetType Kind)> Tickers,
    Guid? CashId,
    bool IsGoverned,
    string Currency = Currencies.PlayMoney,
    IReadOnlyDictionary<string, Guid>? Listings = null);

/// <summary>One holding as the person wants it: a ticker and its shares (zero removes it).</summary>
/// <param name="Kind">What it is, for a ticker the household doesn't know yet: a fund or a company's stock.</param>
public sealed record HoldingTarget(string Ticker, decimal Quantity, AssetType Kind = AssetType.Equity);

/// <summary>
/// The holdings a person wants a Play Money account to have: every holding they want (one left out is removed), and its
/// cash.
/// </summary>
public sealed record HoldingsEditPlan(Guid TenantId, Guid AccountId, IReadOnlyList<HoldingTarget> Holdings, decimal Cash);

/// <summary>What the website writes: rows for any new ticker, then the changes as one transaction (null if nothing changed).</summary>
public sealed record HoldingsEditWrite(LedgerScript Rows, TransactionMessage? Changes);

/// <summary>
/// Turns the holdings a person wants into ledger events for a Play Money account.  Shares come in and go out as transfers
/// of securities (in kind: a flow, not a gain or loss, when the account's return is measured), at the latest price when
/// there is one; cash moves as a deposit or a withdrawal.  Nothing is written for a holding that doesn't change.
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
    /// <param name="now">The time of the changes.</param>
    /// <param name="newKey">Makes a new key.</param>
    public static HoldingsEditWrite Build(HoldingsEditPlan plan, HoldingsEditContext context, DateTimeOffset now, Func<Guid> newKey)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problems(plan, context) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(plan));
        }

        var rows = new List<LedgerScriptOperation>();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork).DateTime);
        var wanted = plan.Holdings.ToDictionary(holding => NewPortfolios.Normalize(holding.Ticker), StringComparer.OrdinalIgnoreCase);
        var held = context.Holdings.ToDictionary(holding => holding.Symbol, StringComparer.OrdinalIgnoreCase);
        var incoming = new List<ActivityItem>();
        var outgoing = new List<ActivityItem>();

        // Every holding the account has: kept at a new quantity, or removed when left out.
        foreach (var holding in context.Holdings)
        {
            var quantity = wanted.TryGetValue(holding.Symbol, out var target) ? target.Quantity : 0m;
            Move(holding.AssetId, quantity - holding.Quantity, holding.Price);
        }

        // Holdings it doesn't have yet, in its currency (the listing added if the household has none in it yet).
        foreach (var (ticker, target) in wanted.Where(pair => !held.ContainsKey(pair.Key) && pair.Value.Quantity > 0m))
        {
            var assetId = context.Listings?.TryGetValue(ticker, out var listed) == true
                ? listed
                : NewPortfolios.AddAsset(rows, ticker, context.Tickers.TryGetValue(ticker, out var known) ? known.Kind : target.Kind, newKey, context.Currency).AssetId;
            Move(assetId, target.Quantity, null);
        }

        var events = new List<EventMessage>();
        if (incoming.Count > 0)
        {
            events.Add(Event(new ReceiveAndDeliverEvent { AccountId = plan.AccountId, TradeDate = today, Reason = DeliveryReason.TransferIn, Items = incoming }));
        }

        if (outgoing.Count > 0)
        {
            events.Add(Event(new ReceiveAndDeliverEvent { AccountId = plan.AccountId, TradeDate = today, Reason = DeliveryReason.TransferOut, Items = outgoing }));
        }

        if (plan.Cash - context.Cash is var cash and not 0m)
        {
            events.Add(Event(new CashMovementEvent
            {
                AccountId = plan.AccountId,
                TradeDate = today,
                Method = context.IsReadOnly ? CashMethod.Other : CashMethod.Ach,
                Items = [new ActivityItem(context.CashId ?? PlayMoneyCash(), cash, cash)],
            }));
        }

        var changes = events.Count == 0 ? null : new TransactionMessage { TransactionId = newKey(), Events = events };
        return new HoldingsEditWrite(new LedgerScript(rows), changes);

        Guid PlayMoneyCash() =>
            NewPortfolios.PlayMoneyCash(rows, new NewPortfolioContext(context.TenantId, Guid.Empty, [], new Dictionary<Guid, int>(), context.Tickers, new HashSet<string>(), null, null, null, 0, []), newKey);

        void Move(Guid assetId, decimal change, decimal? price)
        {
            if (change == 0m)
            {
                return;
            }

            var item = new ActivityItem(assetId, change, price is { } known ? decimal.Round(change * known, 2) : null, price);
            (change > 0m ? incoming : outgoing).Add(item);
        }

        EventMessage Event(AccountActivityEvent activity)
        {
            var eventId = newKey();
            return EventMessages.From(activity, eventId, EventSource.Simulator, $"play-money-by-hand-{eventId:N}", now, now);
        }
    }
}
