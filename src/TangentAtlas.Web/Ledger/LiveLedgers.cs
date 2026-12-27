// <copyright file="LiveLedgers.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Identity;

/// <summary>
/// Keeps each signed-in person's tenants live for the pages that show them.  One Replica per person, shared by every page
/// they have open and kept a few minutes after the last one closes (<see cref="LedgerOptions.KeepAlive"/>), so moving
/// between pages, or a page reconnecting, starts from what is already here.  The Replica is filled and kept current by
/// the ledger's generated sync client, one per tenant: a snapshot, then long polls for the rows changed since, each
/// request made with the person's own token (delegated Ledger.Read).  The ledger decides what they may see; the website
/// only asks for the tables its pages read.
/// </summary>
public sealed partial class LiveLedgers(
    IHttpClientFactory httpClients,
    IServiceScopeFactory scopes,
    LedgerOptions options,
    ILogger<LiveLedgers> logger) : IAsyncDisposable
{
    /// <summary>The name of the HTTP client that reaches the ledger.</summary>
    public const string HttpClientName = "ledger";

    /// <summary>
    /// The tables the signed-in pages read; the sync client adds their parents (accounts, assets, nodes, models).  Every
    /// table the site writes must be here too: a write waits until it comes back by the sync.
    /// </summary>
    public static readonly IReadOnlyList<string> Tables =
        ["Position", "EffectivePrice", "CurrencyRate", "AccountFlow", "AccountDay", "AccountStatistic", "Weight", "Symbol", "Institution", "Edge", "Portfolio", "PortfolioDay", "PortfolioStatistic", "Favorite", "Restriction", "Chart", "ChartMember", "Alert", "PortfolioThermostat", "IndexModel", "Listing", "UserSetting", "TradeAllocation", "OpenAllocation"];

    /// <summary>The ledger's JSON: web names, enums as their names.</summary>
    internal static readonly JsonSerializerOptions Json = CreateJson();

    private const string ListUnread = "The broker's list of tickers can't be read right now, so none can be added. Try again in a minute.";

    private readonly Lock gate = new();
    private readonly Dictionary<string, LiveLedger> ledgers = [];

    /// <summary>What has gone wrong with the ledger, shared by every person's live ledger: one outage is one line, not one per person.</summary>
    private readonly RepeatedProblems problems = new();

    /// <summary>
    /// Leases the person's live ledger, starting it if it isn't running: returns once it holds a snapshot of every one of
    /// their tenants (at once, if it already does).  Dispose the lease when the page closes.
    /// </summary>
    /// <returns>The lease; null if the sign-in names no person.</returns>
    /// <exception cref="MicrosoftIdentityWebChallengeUserException">The person must sign in again (the site lost their token).</exception>
    /// <exception cref="LedgerUnavailableException">The ledger couldn't be read.</exception>
    public async Task<LiveLedgerLease?> AcquireAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (KeyOf(user) is not { } key)
        {
            return null;
        }

        LiveLedger ledger;
        lock (this.gate)
        {
            if (!this.ledgers.TryGetValue(key, out var found) || found.IsStopped)
            {
                found = new LiveLedger(key, user, options.Scopes, options.TenantRefresh, httpClients.CreateClient(HttpClientName), scopes.CreateScope(), logger, this.problems, this.Fail);
                this.ledgers[key] = found;
            }

            ledger = found;
            ledger.Leases++;
            ledger.Generation++;   // cancels a pending stop
        }

        try
        {
            await ledger.Ready.WaitAsync(cancellationToken);
        }
        catch
        {
            this.Release(ledger);
            throw;
        }

        return new LiveLedgerLease(ledger, this.Release);
    }

    public ValueTask DisposeAsync()
    {
        lock (this.gate)
        {
            foreach (var ledger in this.ledgers.Values)
            {
                ledger.Stop();
            }

            this.ledgers.Clear();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>One person's key: their object ID (and directory, when the sign-in names it).</summary>
    private static string? KeyOf(ClaimsPrincipal user) =>
        user.FindFirst(SiteSignIn.ObjectIdClaim)?.Value is { Length: > 0 } objectId
            ? $"{user.FindFirst("tid")?.Value}/{objectId}"
            : null;

    private static JsonSerializerOptions CreateJson()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new JsonStringEnumConverter());
        return json;
    }

    private void Release(LiveLedger ledger)
    {
        int generation;
        lock (this.gate)
        {
            if (--ledger.Leases > 0)
            {
                return;
            }

            generation = ++ledger.Generation;
            if (options.KeepAlive <= TimeSpan.Zero || !ledger.Ready.IsCompletedSuccessfully || ledger.Problem is not null)
            {
                this.Remove(ledger);
                return;
            }
        }

        _ = this.StopLaterAsync(ledger, generation);
    }

    private async Task StopLaterAsync(LiveLedger ledger, int generation)
    {
        await Task.Delay(options.KeepAlive).ConfigureAwait(false);
        lock (this.gate)
        {
            if (ledger.Leases == 0 && ledger.Generation == generation)
            {
                this.Remove(ledger);
            }
        }
    }

    /// <summary>A ledger that stopped following (its token refused, the ledger and the website out of step): the next page starts afresh.</summary>
    private void Fail(LiveLedger ledger)
    {
        lock (this.gate)
        {
            this.Remove(ledger);
        }
    }

    private void Remove(LiveLedger ledger)
    {
        if (this.ledgers.TryGetValue(ledger.Key, out var current) && ReferenceEquals(current, ledger))
        {
            this.ledgers.Remove(ledger.Key);
        }

        ledger.Stop();
    }

    /// <summary>
    /// One person's Replica of their tenants, kept current: a follower per tenant (the generated sync client), and the
    /// list of tenants read again every <see cref="LedgerOptions.TenantRefresh"/>, so a tenant the person joins appears on
    /// their pages, and one they leave goes, without a reload.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable", Justification = "The stopping source has no timer to release; it is cancelled when the ledger stops and collected with it.")]
    internal sealed partial class LiveLedger
    {
        private readonly AtlasLedger.Model.Ledger replica = new();
        private readonly CancellationTokenSource stopping = new();
        private readonly HttpClient http;
        private readonly IServiceScope scope;
        private readonly ClaimsPrincipal user;
        private readonly IReadOnlyList<string> ledgerScopes;
        private readonly TimeSpan tenantRefresh;
        private readonly ILogger logger;
        private readonly RepeatedProblems problems;
        private readonly Action<LiveLedger> fail;
        private readonly Lock viewGate = new();
        private readonly Dictionary<Guid, Follower> followers = [];
        private readonly List<Task> running = [];
        private IReadOnlyList<Guid> tenantIds = [];
        private Dictionary<Guid, Guid> myUserIds = [];
        private volatile LedgerView? view;
        private volatile string? problem;

        public LiveLedger(string key, ClaimsPrincipal user, IReadOnlyList<string> ledgerScopes, TimeSpan tenantRefresh, HttpClient http, IServiceScope scope, ILogger logger, RepeatedProblems problems, Action<LiveLedger> fail)
        {
            this.Key = key;
            this.user = user;
            this.ledgerScopes = ledgerScopes;
            this.tenantRefresh = tenantRefresh;
            this.http = http;
            this.scope = scope;
            this.logger = logger;
            this.problems = problems;
            this.fail = fail;

            // On the thread pool, not under the caller's lock; and without the caller's context: the ledger outlives the
            // request that starts it, so nothing of that request (its HttpContext) should travel with its loops.
            using (ExecutionContext.SuppressFlow())
            {
                this.Ready = Task.Run(this.StartAsync);
            }
        }

        public event Action? Changed;

        public string Key { get; }

        /// <summary>Gets completes when every tenant has its first snapshot; fails with why it couldn't start.</summary>
        public Task Ready { get; }

        /// <summary>Gets the pages' view; null if the person belongs to no tenant.</summary>
        public LedgerView? View => this.view;

        /// <summary>Gets why it stopped following the ledger, if it did: the view is then as it last was.</summary>
        public string? Problem => this.problem;

        public bool IsStopped => this.stopping.IsCancellationRequested;

        // Guarded by the owner's gate.
        public int Leases { get; set; }

        public int Generation { get; set; }

        public void Stop()
        {
            if (this.stopping.IsCancellationRequested)
            {
                return;
            }

            this.stopping.Cancel();
            Task[] tasks;
            lock (this.viewGate)
            {
                tasks = [.. this.running];
            }

            _ = Task.WhenAll(tasks).ContinueWith(_ => this.scope.Dispose(), TaskScheduler.Default);
        }

        /// <summary>
        /// What a new portfolio needs from each of the person's tenants that has a household to put it in, in the order the
        /// ledger lists them.
        /// </summary>
        public IReadOnlyList<NewPortfolioContext> NewPortfolioContexts()
        {
            IReadOnlyList<Guid> listed;
            Dictionary<Guid, Guid> mine;
            lock (this.viewGate)
            {
                (listed, mine) = (this.tenantIds, this.myUserIds);
            }

            return listed
                .Select(tenantId => this.replica.FindPartition(tenantId) is { } partition ? NewPortfolios.ContextOf(partition, tenantId, mine.TryGetValue(tenantId, out var me) ? me : null) : null)
                .OfType<NewPortfolioContext>()
                .ToArray();
        }

        /// <summary>
        /// Writes a new portfolio to the ledger as the person (delegated Ledger.Write): its rows in one batch, then its Play
        /// Money deposit; returns once the person's Replica has the portfolio, so its page can open.
        /// </summary>
        /// <returns>The new portfolio's key.</returns>
        /// <exception cref="LedgerWriteException">The plan has problems, or the ledger refused it.</exception>
        public async Task<Guid> CreatePortfolioAsync(NewPortfolioPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (this.NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (NewPortfolios.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            var write = NewPortfolios.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            await this.PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new portfolio", cancellationToken);

            // Its rows arrive by the sync; wait (briefly) so the page it opens already shows it.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline && !this.Holds(plan.TenantId, write.PortfolioId))
            {
                await Task.Delay(100, cancellationToken);
            }

            return write.PortfolioId;
        }

        /// <summary>
        /// What a new account or a sub-portfolio needs from the tenant that holds a node (a portfolio or an account); null if
        /// none of the person's tenants holds it.
        /// </summary>
        public NewPortfolioContext? NewPortfolioContextOf(Guid nodeId) =>
            this.TenantOf(nodeId) is { } tenantId ? this.NewPortfolioContexts().FirstOrDefault(context => context.TenantId == tenantId) : null;

        /// <summary>
        /// Writes a new Play Money account to the ledger as the person: its rows in one batch, then its starting balance;
        /// returns once the person's Replica has it.
        /// </summary>
        /// <returns>The new account's key.</returns>
        /// <exception cref="LedgerWriteException">The plan has problems, or the ledger refused it.</exception>
        public async Task<Guid> CreateAccountAsync(NewAccountPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (this.NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (NewAccounts.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            var write = NewAccounts.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());

            // A second brokerage account: the one the portfolio trades through is named its primary broker in the same batch.
            if (this.view is { } view && NewAccounts.PrimaryToKeep(plan.Kind, LedgerProjection.FindPortfolio(view, plan.PortfolioId)) is { } keep
                && this.replica.FindPartition(plan.TenantId) is { } partition)
            {
                lock (partition.SyncRoot)
                {
                    if (partition.FindPortfolio(plan.PortfolioId) is { } portfolio)
                    {
                        write = write with
                        {
                            Rows = new LedgerScript([.. write.Rows.Operations, NewPortfolios.UpdateRow("Portfolio", new { portfolio.PortfolioId }, new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = portfolio.BaseCurrency, PrimaryAccountId = keep, ReserveAssetId = portfolio.ReserveAssetId, RowVersion = portfolio.RowVersion })]),
                        };
                    }
                }
            }

            await this.PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new account", cancellationToken);
            return await this.OpenBalanceAsync(plan.TenantId, write, cancellationToken);
        }

        /// <summary>
        /// Gives an account just written what was put in, if anything; returns once the person's Replica has both.  A brokerage
        /// account is opened at the Play Money Brokerage first, with nothing in it, and once the Brokerage has it, the amount
        /// is added as its cash (founder, December 17); any other account gets it as its opening balance.  Safe to send again:
        /// opening it again changes nothing, and the amount carries its own key, so it is taken once.
        /// </summary>
        /// <returns>The account's key.</returns>
        /// <exception cref="OpeningBalanceException">The amount wasn't taken; the account is there.</exception>
        public async Task<Guid> OpenBalanceAsync(Guid tenantId, NewAccountWrite write, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(write);
            if (write.AtBroker || write.Balance is not null)
            {
                try
                {
                    if (write.AtBroker)
                    {
                        await this.PostAsync<object?>($"v1/tenants/{tenantId}/accounts/{write.AccountId}/open", null, Json, "The account was added, but the Play Money Brokerage didn't open it", cancellationToken);
                        if (write.Balance is { } cash)
                        {
                            await this.PostAsync($"v1/tenants/{tenantId}/accounts/{write.AccountId}/holdings", new HoldingsChangeRequest(cash.TransactionId, [], cash.Amount), Json, "The account was opened, but its cash wasn't added", cancellationToken);
                        }
                    }
                    else
                    {
                        await this.PostAsync($"v1/tenants/{tenantId}/accounts/{write.AccountId}/opening-balance", write.Balance, Json, "The account was added, but its opening balance wasn't", cancellationToken);
                    }
                }
                catch (LedgerWriteException exception)
                {
                    throw new OpeningBalanceException(exception.Message, write, exception);
                }
            }

            // Until the Replica has the account, and its balance if it was given one, so the page that follows shows both.
            await this.WaitUntilAsync(() => this.HasArrived(tenantId, write.AccountId, write.Balance is not null), cancellationToken);
            return write.AccountId;
        }

        /// <summary>What editing an account's holdings needs; null if none of the person's tenants holds the account.</summary>
        public HoldingsEditContext? HoldingsEditContextOf(Guid accountId) =>
            this.TenantOf(accountId) is { } tenantId && this.replica.FindPartition(tenantId) is { } partition ? HoldingEdits.ContextOf(partition, tenantId, accountId) : null;

        /// <summary>
        /// Writes a Play Money account's holdings as the person wants them: rows for any new ticker, then what it should
        /// hold, from which the ledger works out what changes; returns once the person's Replica has seen the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">The plan has problems, or the ledger refused it.</exception>
        public async Task EditHoldingsAsync(HoldingsEditPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (this.HoldingsEditContextOf(plan.AccountId) is not { } context || context.TenantId != plan.TenantId)
            {
                throw new LedgerWriteException("That account isn't one of yours.");
            }

            if (HoldingEdits.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            // Each new ticker as the broker lists it (BRK.B is its BRK-B, a fund is a fund), so the plan is checked again.
            plan = await this.ListedAsync(plan, context, cancellationToken);
            if (HoldingEdits.Problems(plan, context) is { Count: > 0 } repeated)
            {
                throw new LedgerWriteException(string.Join(" ", repeated));
            }

            var write = HoldingEdits.Build(plan, context, () => Guid.CreateVersion7());
            if (write.Rows.Operations.Count > 0)
            {
                await this.PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new tickers", cancellationToken);
            }

            if (write.Changes is { } changes)
            {
                await this.PostAsync($"v1/tenants/{plan.TenantId}/accounts/{plan.AccountId}/holdings", changes, Json, "The ledger didn't take the changes", cancellationToken, tellsWhy: true);
                var before = context.Holdings.Select(holding => (holding.AssetId, holding.Quantity)).Append((Guid.Empty, context.Cash)).ToArray();
                await this.WaitUntilAsync(
                    () => this.HoldingsEditContextOf(plan.AccountId) is { } now && !now.Holdings.Select(holding => (holding.AssetId, holding.Quantity)).Append((Guid.Empty, now.Cash)).SequenceEqual(before),
                    cancellationToken);
            }
        }

        /// <summary>
        /// Sets a portfolio's base currency as the person: the currency its values are shown in (<c>currency-design.md</c>).
        /// Dollars are stored as none (the default).  Returns once the person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, a currency the household doesn't have, or the
        /// ledger refused it.</exception>
        public async Task SetBaseCurrencyAsync(Guid portfolioId, string currency, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(currency);
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            PortfolioDto row;
            lock (partition.SyncRoot)
            {
                if (partition.FindPortfolio(portfolioId) is not { } portfolio)
                {
                    throw new LedgerWriteException("That portfolio isn't one of yours.");
                }

                if (currency != Currencies.Dollar && !partition.Assets.Any(asset => asset.AssetType == AtlasLedger.Model.AssetType.Cash && asset.QuoteCurrency == currency))
                {
                    throw new LedgerWriteException($"{currency} isn't a currency this household holds.");
                }

                row = new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = currency == Currencies.Dollar ? null : currency, PrimaryAccountId = portfolio.PrimaryAccountId, ReserveAssetId = portfolio.ReserveAssetId, RowVersion = portfolio.RowVersion };
            }

            var script = new LedgerScript([NewPortfolios.UpdateRow("Portfolio", new { row.PortfolioId }, row)]);
            await this.PostAsync($"v1/tenants/{tenantId}/batch", script, Json, "The ledger didn't take the base currency", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return (partition.FindPortfolio(portfolioId)?.BaseCurrency ?? Currencies.Dollar) == currency;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Sets a portfolio's primary brokerage account as the person (<c>model-rules.md</c> rule 4): when more than one of
        /// its tradable accounts holds a currency, the primary trades it and the others are counted.  None clears it.
        /// Returns once the person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, not a brokerage account they can trade, or the
        /// ledger refused it.</exception>
        public async Task SetPrimaryAccountAsync(Guid portfolioId, Guid? accountId, CancellationToken cancellationToken)
        {
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            PortfolioDto row;
            lock (partition.SyncRoot)
            {
                if (partition.FindPortfolio(portfolioId) is not { } portfolio)
                {
                    throw new LedgerWriteException("That portfolio isn't one of yours.");
                }

                if (accountId is { } chosen && partition.FindAccount(chosen) is not { AccountType: AtlasLedger.Model.AccountType.Brokerage, IsReadOnly: false })
                {
                    throw new LedgerWriteException("Only a brokerage account that can be traded can be the primary.");
                }

                row = new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = portfolio.BaseCurrency, PrimaryAccountId = accountId, ReserveAssetId = portfolio.ReserveAssetId, RowVersion = portfolio.RowVersion };
            }

            var script = new LedgerScript([NewPortfolios.UpdateRow("Portfolio", new { row.PortfolioId }, row)]);
            await this.PostAsync($"v1/tenants/{tenantId}/batch", script, Json, "The ledger didn't take the primary brokerage account", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindPortfolio(portfolioId)?.PrimaryAccountId == accountId;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Sets a portfolio's reserve asset as the person (founder, December 8, 2026; a setting, set once): what its model holds
        /// whatever it doesn't put in its securities.  It must be what the trading broker offers: its cash (saved as none) or
        /// one of its listings.  Returns once the person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, not something its broker offers, or the ledger
        /// refused it.</exception>
        public async Task SetReserveAssetAsync(Guid portfolioId, Guid? assetId, CancellationToken cancellationToken)
        {
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            PortfolioDto row;
            lock (partition.SyncRoot)
            {
                if (partition.FindPortfolio(portfolioId) is not { } portfolio)
                {
                    throw new LedgerWriteException("That portfolio isn't one of yours.");
                }

                if (assetId is { } chosen && partition.FindAsset(chosen) is not { AssetType: not AtlasLedger.Model.AssetType.Cash })
                {
                    throw new LedgerWriteException("The reserve asset is a security its broker offers, or none for the broker's cash.");
                }

                row = new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = portfolio.BaseCurrency, PrimaryAccountId = portfolio.PrimaryAccountId, ReserveAssetId = assetId, RowVersion = portfolio.RowVersion };
            }

            var script = new LedgerScript([NewPortfolios.UpdateRow("Portfolio", new { row.PortfolioId }, row)]);
            await this.PostAsync($"v1/tenants/{tenantId}/batch", script, Json, "The ledger didn't take the reserve asset", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindPortfolio(portfolioId)?.ReserveAssetId == assetId;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Saves how a portfolio is managed (founder, November 29: Manual, Target weights or Personal index; or as the
        /// portfolio above it), with what was added and removed on its page, in one batch (<see cref="Management.Build"/>).
        /// Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, a plan with a problem, or the ledger refused it.</exception>
        public async Task SetManagementAsync(Guid portfolioId, ManagementPlan plan, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, CancellationToken cancellationToken, IReadOnlyDictionary<string, decimal>? weights = null)
        {
            ArgumentNullException.ThrowIfNull(plan);
            ArgumentNullException.ThrowIfNull(added);
            ArgumentNullException.ThrowIfNull(removed);
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition || LedgerProjection.FindPortfolio(this.View, portfolioId) is not { } shown)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            if (Management.TakesLines(plan.Mode) && shown.OfferProblem(added) is { } unoffered)
            {
                throw new LedgerWriteException(unoffered);
            }

            IReadOnlyList<LedgerScriptOperation> rows;
            lock (partition.SyncRoot)
            {
                if (partition.FindPortfolio(portfolioId) is not { } portfolio || partition.FindNode(portfolioId) is not { } node)
                {
                    throw new LedgerWriteException("That portfolio isn't one of yours.");
                }

                // The nearest active portfolio above it with a model: the one it follows when it has none of its own.
                string? parent = null;
                AtlasLedger.Model.Replica.Model? inherited = null;
                var seen = new HashSet<Guid> { node.NodeId };
                for (var above = node.EdgeByChild?.Parent; above is not null && seen.Add(above.NodeId); above = above.EdgeByChild?.Parent)
                {
                    if (above.NodeStatus == NodeStatus.Active && above.Portfolio is { Model: { } model })
                    {
                        (parent, inherited) = (above.DisplayName, model);
                        break;
                    }
                }

                var governing = portfolio.Model ?? inherited;
                var context = new ManagementContext(
                    new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = portfolio.BaseCurrency, PrimaryAccountId = portfolio.PrimaryAccountId, ReserveAssetId = portfolio.ReserveAssetId, RowVersion = portfolio.RowVersion },
                    node.DisplayName,
                    governing is null ? null : new ModelDto { ModelId = governing.ModelId, Name = governing.Name, ModelKind = governing.ModelKind, CashRule = governing.CashRule, CashAmount = governing.CashAmount, Band = governing.Band, RowVersion = governing.RowVersion, },
                    portfolio.Model is not null,
                    portfolio.Model?.IndexModel is { } index ? new IndexModelDto { ModelId = index.ModelId, Companies = index.Companies, IndexCode = index.IndexCode, VolatilityTarget = index.VolatilityTarget, RowVersion = index.RowVersion } : null,
                    parent,
                    Management.Kept(shown.Holdings.Where(holding => !holding.IsCash).Select(holding => new SecurityChoice(holding.Symbol, holding.Name, holding.Class, holding.SecurityCurrency)), shown.Model),
                    ModelChanges.ListingsOf(partition));
                if (Management.Problem(plan, parent) is { } problem)
                {
                    throw new LedgerWriteException(problem);
                }

                rows = Management.Build(plan, context, added, removed, () => Guid.CreateVersion7(), weights);
            }

            if (rows.Count == 0)
            {
                return;
            }

            // Any of these may be all that changed: a first Manual model is managed as it was, and a turned dial keeps its companies.
            static (Guid?, int?, decimal?, string?) StateOf(ModelView? model) => (model?.ModelId, model?.Companies, model?.VolatilityTarget, model?.IndexCode);
            var before = StateOf(shown.Model);
            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the change", cancellationToken);
            await this.WaitUntilAsync(
                () => LedgerProjection.FindPortfolio(this.View, portfolioId) is { } now && StateOf(now.Model) != before,
                cancellationToken);
        }

        /// <summary>
        /// Saves the General section of a member's Settings (founder, November 29: one Settings page for portfolios and
        /// accounts alike, as Simplifi's): its name and description, and a portfolio's base currency, in one batch.  Returns
        /// once the person's Replica has them.
        /// </summary>
        /// <param name="nodeId">The portfolio or account.</param>
        /// <param name="name">Its name.</param>
        /// <param name="description">Its description; blank for none.</param>
        /// <param name="currency">A portfolio's base currency; null for an account, which has none.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <exception cref="LedgerWriteException">Not one of theirs, a name or description too long or missing, a currency the
        /// household doesn't have, or the ledger refused it.</exception>
        public async Task SetGeneralAsync(Guid nodeId, string name, string? description, string? currency, CancellationToken cancellationToken)
        {
            var problems = new List<string>();
            NewPortfolios.NameProblems(name, description, problems);
            if (problems.Count > 0)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            if (this.TenantOf(nodeId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            var trimmed = name.Trim();
            var note = NewPortfolios.DescriptionOf(description);
            var operations = new List<LedgerScriptOperation>();
            lock (partition.SyncRoot)
            {
                if (partition.FindNode(nodeId) is not { NodeType: NodeType.Portfolio or NodeType.Account } node)
                {
                    throw new LedgerWriteException("That isn't one of yours.");
                }

                if (node.DisplayName != trimmed || node.Description != note)
                {
                    operations.Add(NewPortfolios.UpdateRow("Node", new { node.NodeId }, new NodeDto
                    {
                        NodeId = node.NodeId,
                        DisplayName = trimmed,
                        FullName = trimmed,
                        Description = note,
                        NodeType = node.NodeType,
                        NodeStatus = node.NodeStatus,
                        RowVersion = node.RowVersion,
                    }));
                }

                if (currency is not null)
                {
                    if (partition.FindPortfolio(nodeId) is not { } portfolio)
                    {
                        throw new LedgerWriteException("Only a portfolio has a base currency.");
                    }

                    if (currency != Currencies.Dollar && !partition.Assets.Any(asset => asset.AssetType == AtlasLedger.Model.AssetType.Cash && asset.QuoteCurrency == currency))
                    {
                        throw new LedgerWriteException($"{currency} isn't a currency this household holds.");
                    }

                    var stored = currency == Currencies.Dollar ? null : currency;
                    if (portfolio.BaseCurrency != stored)
                    {
                        operations.Add(NewPortfolios.UpdateRow("Portfolio", new { portfolio.PortfolioId }, new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = stored, PrimaryAccountId = portfolio.PrimaryAccountId, ReserveAssetId = portfolio.ReserveAssetId, RowVersion = portfolio.RowVersion }));
                    }
                }
            }

            if (operations.Count == 0)
            {
                return;
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(operations), Json, "The ledger didn't take the change", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(nodeId) is { } now && now.DisplayName == trimmed && now.Description == note
                            && (currency is null || (partition.FindPortfolio(nodeId)?.BaseCurrency ?? Currencies.Dollar) == currency);
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Stars or unstars a member for the person (a portfolio, an account or a chart): a star puts it on their dashboard as
        /// a card, after the ones already there.  Favorites are the person's own, not the household's.  Returns once the
        /// person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their members, the ledger hasn't said who they are in its
        /// household, or the ledger refused it.</exception>
        public async Task SetFavoriteAsync(Guid nodeId, bool starred, CancellationToken cancellationToken)
        {
            if (this.TenantOf(nodeId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            Guid me;
            lock (this.viewGate)
            {
                if (!this.myUserIds.TryGetValue(tenantId, out me))
                {
                    throw new LedgerWriteException("Your star can't be saved just now: the ledger hasn't said who you are in this household yet.");
                }
            }

            LedgerScriptOperation? operation = null;
            lock (partition.SyncRoot)
            {
                if (partition.FindNode(nodeId) is not { NodeType: NodeType.Portfolio or NodeType.Account or NodeType.Chart, NodeStatus: NodeStatus.Active })
                {
                    throw new LedgerWriteException("That isn't one of your portfolios, accounts or charts.");
                }

                var mine = partition.Favorites.Where(favorite => favorite.UserId == me).ToArray();
                var existing = mine.FirstOrDefault(favorite => favorite.NodeId == nodeId);
                if (starred && existing is null)
                {
                    var position = mine.Select(favorite => favorite.Position).DefaultIfEmpty(-1).Max() + 1;
                    operation = NewPortfolios.InsertRow("Favorite", new FavoriteDto { UserId = me, NodeId = nodeId, Position = position });
                }
                else if (!starred && existing is not null)
                {
                    operation = NewPortfolios.DeleteRow("Favorite", new { existing.UserId, existing.NodeId }, existing.RowVersion);
                }
            }

            if (operation is null)
            {
                return;   // already as asked
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, starred ? "The ledger didn't take the star" : "The ledger didn't take the star off", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.Favorites.Any(favorite => favorite.UserId == me && favorite.NodeId == nodeId) == starred;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// One of the person's own settings in the household a member belongs to (founder, December 8: the same on every device
        /// they use); null when they haven't made it.
        /// </summary>
        /// <param name="nodeId">A member of the household (the portfolio whose page is shown).</param>
        /// <param name="name">The setting's name ("holdings.view").</param>
        /// <returns>Its value, or null.</returns>
        public string? SettingOf(Guid nodeId, string name)
        {
            if (this.TenantOf(nodeId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                return null;
            }

            Guid me;
            lock (this.viewGate)
            {
                if (!this.myUserIds.TryGetValue(tenantId, out me))
                {
                    return null;
                }
            }

            lock (partition.SyncRoot)
            {
                return partition.UserSettings.FirstOrDefault(setting => setting.UserId == me && setting.Name == name)?.Value;
            }
        }

        /// <summary>
        /// Saves one of the person's own settings in the household a member belongs to, so every device they use shows the
        /// same (founder, December 8).  Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their members, the ledger hasn't said who they are in its
        /// household, or the ledger refused it.</exception>
        public async Task SetSettingAsync(Guid nodeId, string name, string value, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(value);
            if (this.TenantOf(nodeId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            Guid me;
            lock (this.viewGate)
            {
                if (!this.myUserIds.TryGetValue(tenantId, out me))
                {
                    throw new LedgerWriteException("Your setting can't be saved just now: the ledger hasn't said who you are in this household yet.");
                }
            }

            LedgerScriptOperation operation;
            lock (partition.SyncRoot)
            {
                var existing = partition.UserSettings.FirstOrDefault(setting => setting.UserId == me && setting.Name == name);
                if (existing?.Value == value)
                {
                    return;   // already as asked
                }

                operation = existing is null
                    ? NewPortfolios.InsertRow("UserSetting", new UserSettingDto { UserId = me, Name = name, Value = value })
                    : NewPortfolios.UpdateRow("UserSetting", new { existing.UserId, existing.Name }, new UserSettingDto { UserId = me, Name = name, Value = value, RowVersion = existing.RowVersion });
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, "The ledger didn't take the setting", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.UserSettings.Any(setting => setting.UserId == me && setting.Name == name && setting.Value == value);
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Puts the person's stars in the order given (founder, November 28: the dashboard's cards dragged into place): each
        /// favorite whose place changed is written with its new one.  Returns once the person's Replica has them.
        /// </summary>
        /// <param name="nodeIds">The starred members, in the order wanted.</param>
        /// <exception cref="LedgerWriteException">The ledger hasn't said who they are, or it refused the change.</exception>
        public async Task SetFavoriteOrderAsync(IReadOnlyList<Guid> nodeIds, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(nodeIds);
            if (nodeIds.Count == 0 || this.TenantOf(nodeIds[0]) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                return;
            }

            Guid me;
            lock (this.viewGate)
            {
                if (!this.myUserIds.TryGetValue(tenantId, out me))
                {
                    throw new LedgerWriteException("The order can't be saved just now: the ledger hasn't said who you are in this household yet.");
                }
            }

            var operations = new List<LedgerScriptOperation>();
            lock (partition.SyncRoot)
            {
                var mine = partition.Favorites.Where(favorite => favorite.UserId == me).ToDictionary(favorite => favorite.NodeId);
                var position = 0;
                foreach (var nodeId in nodeIds.Where(mine.ContainsKey))
                {
                    var favorite = mine[nodeId];
                    if (favorite.Position != position)
                    {
                        operations.Add(NewPortfolios.UpdateRow("Favorite", new { favorite.UserId, favorite.NodeId }, new FavoriteDto { UserId = me, NodeId = nodeId, Position = position, RowVersion = favorite.RowVersion }));
                    }

                    position++;
                }
            }

            if (operations.Count == 0)
            {
                return;
            }

            var wanted = nodeIds.ToArray();
            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(operations), Json, "The ledger didn't take the cards' order", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.Favorites.Where(favorite => favorite.UserId == me).OrderBy(favorite => favorite.Position).Select(favorite => favorite.NodeId).Where(wanted.Contains).SequenceEqual(wanted.Where(nodeId => partition.Favorites.Any(favorite => favorite.UserId == me && favorite.NodeId == nodeId)));
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Writes a new chart as the person (founder, November 28): its node in its place, its members, and the person's star
        /// on it; returns once the person's Replica has it.
        /// </summary>
        /// <returns>The new chart's key.</returns>
        /// <exception cref="LedgerWriteException">The plan has problems, a member isn't the household's, or the ledger
        /// refused it.</exception>
        public async Task<Guid> CreateChartAsync(NewChartPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (this.NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context || this.replica.FindPartition(plan.TenantId) is not { } partition)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (Charts.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            CheckMembers(partition, plan.ParentId, plan.MemberIds);
            var (chartId, rows) = Charts.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            await this.PostAsync($"v1/tenants/{plan.TenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the new chart", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(chartId) is not null;
                    }
                },
                cancellationToken);
            return chartId;
        }

        /// <summary>
        /// Sets what a chart shows, in order: its members are exactly these (founder, November 28: "you decide which
        /// portfolios are part of this chart").  Returns once the person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their charts, a member isn't the household's, or the ledger
        /// refused it.</exception>
        public async Task SetChartMembersAsync(Guid chartId, IReadOnlyList<Guid> memberIds, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(memberIds);
            if (this.TenantOf(chartId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That chart isn't one of yours.");
            }

            if (memberIds.Distinct().Count() > Charts.MostMembers)
            {
                throw new LedgerWriteException($"A chart compares at most {Charts.MostMembers}.");
            }

            IReadOnlyList<LedgerScriptOperation> rows;
            lock (partition.SyncRoot)
            {
                if (partition.FindNode(chartId) is not { NodeType: NodeType.Chart, NodeStatus: NodeStatus.Active } chart)
                {
                    throw new LedgerWriteException("That chart isn't one of yours.");
                }

                CheckMembers(partition, chart.EdgeByChild?.ParentNodeId ?? Guid.Empty, memberIds);
                rows = Charts.MembersChange(chartId, [.. chart.ChartMembersByChart.Select(member => (member.NodeId, member.Position, member.RowVersion))], memberIds);
            }

            if (rows.Count == 0)
            {
                return;
            }

            var wanted = memberIds.Distinct().ToArray();
            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the chart's members", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(chartId)?.ChartMembersByChart.OrderBy(member => member.Position).Select(member => member.NodeId).SequenceEqual(wanted) == true;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Remembers the window a chart shows (founder, November 28: "we should remember the window settings for the chart"),
        /// on the chart, for everyone who opens it.  Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their charts, or the ledger refused it.</exception>
        public async Task SetChartPeriodAsync(Guid chartId, ChartPeriod period, CancellationToken cancellationToken)
        {
            if (this.TenantOf(chartId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That chart isn't one of yours.");
            }

            LedgerScriptOperation operation;
            lock (partition.SyncRoot)
            {
                if (partition.FindNode(chartId) is not { NodeType: NodeType.Chart, NodeStatus: NodeStatus.Active } chart)
                {
                    throw new LedgerWriteException("That chart isn't one of yours.");
                }

                if (chart.Chart?.Period == period)
                {
                    return;
                }

                operation = Charts.PeriodChange(chartId, period, chart.Chart?.RowVersion);
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, "The ledger didn't take the chart's window", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(chartId)?.Chart?.Period == period;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Commit Changes (founder, November 27; <c>model-lines-design.md</c>): what the person added and removed on a
        /// portfolio's page, saved to its own model in one batch: each security added a line with no weight (held as it is),
        /// each holding removed a line of zero (sold at the next rebalance), each weight typed the line's fraction.  Returns
        /// once the person's Replica has them.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, its model can't take lines (a parent's, or a
        /// personal index), or the ledger refused it.</exception>
        public async Task CommitModelAsync(Guid portfolioId, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, IReadOnlyDictionary<string, decimal> weights, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(added);
            ArgumentNullException.ThrowIfNull(removed);
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            var shown = LedgerProjection.FindPortfolio(this.View, portfolioId);
            var model = shown?.Model;
            if ((ModelChanges.Problem(model) ?? shown?.OfferProblem(added)) is { } problem)
            {
                throw new LedgerWriteException(problem);
            }

            IReadOnlyList<LedgerScriptOperation> rows;
            lock (partition.SyncRoot)
            {
                rows = ModelChanges.Build(model!, added, removed, ModelChanges.ListingsOf(partition), () => Guid.CreateVersion7(), weights);
            }

            if (rows.Count == 0)
            {
                return;
            }

            var before = model!.Lines.Select(line => (line.AssetId, line.Fraction)).ToHashSet();
            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the model's changes", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindModel(model.ModelId) is { } now && !now.Weights.Select(weight => (weight.AssetId, weight.Fraction)).ToHashSet().SetEquals(before);
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// A security's latest price, as the ledger has it, in the household that holds a portfolio: the price of the asset
        /// listed under the ticker in the currency (founder, December 12: the website gets every price from the ledger).  Null
        /// when the household has no such asset (an addition not yet committed) or the ledger hasn't priced it.
        /// </summary>
        public LatestPrice? LatestPriceOf(Guid portfolioId, string ticker, string currency)
        {
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                return null;
            }

            lock (partition.SyncRoot)
            {
                var scheme = string.Equals(ticker, currency, StringComparison.Ordinal) ? SymbolScheme.Currency : SymbolScheme.Ticker;
                return partition.FindSymbol(scheme, ticker, currency) is { } symbol && partition.FindAsset(symbol.NodeId)?.EffectivePrice is { } price
                    ? new LatestPrice(price.Price, price.AsOf)
                    : null;
            }
        }

        /// <summary>
        /// What the portfolio page's search looks through, for a portfolio: the household's securities listed in a currency
        /// (the portfolio's base currency, the currency its accounts trade in), largest holding first.  The full US list comes
        /// with the ledger's ticker list (model-lines-design.md §8, step 2).  Empty if the portfolio isn't the person's.
        /// </summary>
        public IReadOnlyList<SecurityChoice> SecurityChoicesOf(Guid portfolioId, string currency)
        {
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                return [];
            }

            lock (partition.SyncRoot)
            {
                return SecuritySearch.ChoicesOf(partition, currency);
            }
        }

        /// <summary>
        /// Deletes a member: closes a portfolio or an account, so the household's pages no longer show it while its history
        /// stays in the books.  A portfolio is closed only when empty (founder, November 27): its accounts and portfolios
        /// must be moved or deleted first.  The person's star on it goes with it.  Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios or accounts, a portfolio with something in
        /// it, or the ledger refused it.</exception>
        public async Task CloseAsync(Guid nodeId, CancellationToken cancellationToken)
        {
            if (this.TenantOf(nodeId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            Guid? me;
            lock (this.viewGate)
            {
                me = this.myUserIds.TryGetValue(tenantId, out var userId) ? userId : null;
            }

            var operations = new List<LedgerScriptOperation>();
            lock (partition.SyncRoot)
            {
                if (partition.FindNode(nodeId) is not { NodeType: NodeType.Portfolio or NodeType.Account or NodeType.Chart, NodeStatus: NodeStatus.Active } node)
                {
                    throw new LedgerWriteException("That isn't one of your portfolios, accounts or charts.");
                }

                var inside = partition.Nodes.Count(child => child.EdgeByChild?.ParentNodeId == nodeId && child.NodeStatus == NodeStatus.Active);
                if (node.NodeType == NodeType.Portfolio && inside > 0)
                {
                    throw new LedgerWriteException($"{node.DisplayName} isn't empty: move or delete the {(inside == 1 ? "member" : $"{inside} members")} in it first.");
                }

                operations.Add(NewPortfolios.UpdateRow("Node", new { node.NodeId }, new NodeDto
                {
                    NodeId = node.NodeId,
                    DisplayName = node.DisplayName,
                    FullName = node.FullName,
                    Description = node.Description,
                    NodeType = node.NodeType,
                    NodeStatus = NodeStatus.Closed,
                    RowVersion = node.RowVersion,
                }));
                if (me is { } userId && partition.Favorites.FirstOrDefault(favorite => favorite.UserId == userId && favorite.NodeId == nodeId) is { } star)
                {
                    operations.Add(NewPortfolios.DeleteRow("Favorite", new { star.UserId, star.NodeId }, star.RowVersion));
                }
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(operations), Json, "The ledger didn't take the delete", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(nodeId)?.NodeStatus == NodeStatus.Closed;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Restricts a security on a portfolio, or lifts the restriction (founder, November 27): by ticker or currency code,
        /// in any currency; the portfolio and everything beneath it never hold it, and what is held is sold at the next
        /// rebalance.  Only the portfolio that set a restriction can lift it.  Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, a restriction a parent set, or the ledger
        /// refused it.</exception>
        public async Task SetRestrictedAsync(Guid portfolioId, string scheme, string code, bool restricted, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            code = code.Trim().ToUpperInvariant();
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            LedgerScriptOperation? operation = null;
            lock (partition.SyncRoot)
            {
                if (partition.FindPortfolio(portfolioId) is not { } portfolio)
                {
                    throw new LedgerWriteException("That portfolio isn't one of yours.");
                }

                var own = portfolio.Restrictions.FirstOrDefault(item => item.Scheme == scheme && string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase));
                if (restricted && own is null)
                {
                    operation = NewPortfolios.InsertRow("Restriction", new RestrictionDto { PortfolioId = portfolioId, Scheme = scheme, Code = code });
                }
                else if (!restricted && own is not null)
                {
                    operation = NewPortfolios.DeleteRow("Restriction", new { own.PortfolioId, own.Scheme, own.Code }, own.RowVersion);
                }
                else if (!restricted)
                {
                    throw new LedgerWriteException($"{code} is restricted by a portfolio above this one: only it can allow {code}.");
                }
            }

            if (operation is null)
            {
                return;
            }

            await this.PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, restricted ? "The ledger didn't take the restriction" : "The ledger didn't lift the restriction", cancellationToken);
            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindPortfolio(portfolioId)?.Restrictions.Any(item => item.Scheme == scheme && string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase)) == restricted;
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Clears failed trades in a portfolio (state-machine design §15; founder, December 9): the site names the trade,
        /// and the ledger checks that it failed, records who cleared it and when, and discards it, both legs; the next run decides again from the holdings as
        /// they are.  Only a trade that failed, in an account in this portfolio, is cleared.
        /// </summary>
        /// <param name="portfolioId">The portfolio.</param>
        /// <param name="tradeAllocationIds">The failed trades.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <returns>A task that completes once the ledger has discarded them.</returns>
        /// <exception cref="LedgerWriteException">One isn't a failed trade of this portfolio's, or the ledger refused.</exception>
        public async Task ClearFailedTradesAsync(Guid portfolioId, IReadOnlyCollection<Guid> tradeAllocationIds, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(tradeAllocationIds);
            if (this.TenantOf(portfolioId) is not { } tenantId || this.replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            var trades = tradeAllocationIds.Distinct().ToArray();
            lock (partition.SyncRoot)
            {
                if (!trades.All(id => partition.FindTradeAllocation(id) is { Status: TradeAllocationStatus.Failed } stored && partition.FindNode(stored.AccountId) is { } account && IsWithin(account, portfolioId)))
                {
                    throw new LedgerWriteException("That trade isn't a failed trade of this portfolio's.");
                }
            }

            foreach (var id in trades)
            {
                await this.PostAsync($"v1/tenants/{tenantId}/failed-trades/{id}/clear", new { }, Json, "The ledger didn't clear the trade", cancellationToken);
            }

            await this.WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return trades.All(id => partition.FindTradeAllocation(id) is null);
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// The ledger's US list, searched (a query) or looked up (tickers), as securities a portfolio can hold: each offered
        /// in the portfolio's currency (a Play Money portfolio's are the Play Money listings, which take the real one's
        /// market data).  Empty while the ledger's list isn't loaded.
        /// </summary>
        /// <exception cref="LedgerUnavailableException">The ledger didn't answer.</exception>
        public async Task<IReadOnlyList<SecurityChoice>> ListedSecuritiesAsync(Guid portfolioId, string? query, IReadOnlyList<string>? codes, string currency, CancellationToken cancellationToken)
        {
            if (this.TenantOf(portfolioId) is not { } tenantId)
            {
                return [];
            }

            var path = codes is { Count: > 0 }
                ? $"v1/tenants/{tenantId}/securities?codes={Uri.EscapeDataString(string.Join(',', codes))}"
                : $"v1/tenants/{tenantId}/securities?q={Uri.EscapeDataString(query ?? string.Empty)}&take={SecuritySearch.MostListed}";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to its securities list.");
            }

            var listed = await response.Content.ReadFromJsonAsync<ListedSecurityAnswer[]>(Json, cancellationToken) ?? [];
            return
            [
                .. listed.Select(security => new SecurityChoice(
                    security.Code,
                    security.Name,
                    Enum.TryParse<AssetType>(security.AssetType, ignoreCase: true, out var type) ? AssetClasses.Of(type) : AssetClass.Stocks,
                    currency,
                    Exchange: security.Exchange)),
            ];
        }

        /// <summary>
        /// The raw market history of some tickers (five years and a quarter, with the risk-free rate), from the ledger, as
        /// the person: a member of the tenant may read it.
        /// </summary>
        /// <exception cref="LedgerUnavailableException">The ledger couldn't be read.</exception>
        public async Task<MarketHistoryAnswer> GetMarketHistoryAsync(Guid tenantId, IReadOnlyList<string> tickers, CancellationToken cancellationToken)
        {
            var path = $"v1/tenants/{tenantId}/market/history?tickers={Uri.EscapeDataString(string.Join(',', tickers))}";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
            }

            return await response.Content.ReadFromJsonAsync<MarketHistoryAnswer>(Json, cancellationToken)
                ?? throw new LedgerUnavailableException("The ledger's market history was empty.");
        }

        /// <summary>The indexes the ledger has rankings kept for ("TA500"), as the person: what a personal index may be ranked by.</summary>
        /// <exception cref="LedgerUnavailableException">The ledger couldn't be read.</exception>
        public async Task<IReadOnlyList<string>> GetIndexCodesAsync(Guid tenantId, CancellationToken cancellationToken)
        {
            var path = $"v1/tenants/{tenantId}/market/rankings/indexes";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
            }

            var answer = await response.Content.ReadFromJsonAsync<MarketIndexesAnswer>(Json, cancellationToken);
            return answer?.IndexCodes ?? [];
        }

        /// <summary>The ledger's kept rankings of an index ("TA500"), oldest first, as the person: a member of the tenant may read them.</summary>
        /// <exception cref="LedgerUnavailableException">The ledger couldn't be read.</exception>
        public async Task<MarketRankingsAnswer> GetRankingsAsync(Guid tenantId, string indexCode, CancellationToken cancellationToken)
        {
            var path = $"v1/tenants/{tenantId}/market/rankings?index={Uri.EscapeDataString(indexCode)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
            }

            return await response.Content.ReadFromJsonAsync<MarketRankingsAnswer>(Json, cancellationToken)
                ?? throw new LedgerUnavailableException("The ledger's rankings were empty.");
        }

        /// <summary>A security's fundamentals; null when the vendor has none for it.</summary>
        /// <param name="tenantId">A tenant the person belongs to (the route's).</param>
        /// <param name="ticker">The ticker.</param>
        /// <param name="cancellationToken">Cancels the request.</param>
        /// <returns>Its fundamentals, or null.</returns>
        public async Task<SecurityFundamentalsAnswer?> GetFundamentalsAsync(Guid tenantId, string ticker, CancellationToken cancellationToken)
        {
            var path = $"v1/tenants/{tenantId}/securities/{Uri.EscapeDataString(ticker)}/fundamentals";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
            }

            return await response.Content.ReadFromJsonAsync<SecurityFundamentalsAnswer>(Json, cancellationToken);
        }

        /// <summary>The ledger's reasons for refusing an entry, in its words; null when it gave none.</summary>
        private static string? ReasonsOf(string body)
        {
            try
            {
                return JsonSerializer.Deserialize<TransactionResult>(body, Json)?.Problems is { Count: > 0 } reasons ? string.Join(" ", reasons) : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>Whether a node is a portfolio or sits beneath it.</summary>
        private static bool IsWithin(Node node, Guid portfolioId)
        {
            var seen = new HashSet<Guid>();
            for (var current = node; current is not null && seen.Add(current.NodeId); current = current.EdgeByChild?.Parent)
            {
                if (current.NodeId == portfolioId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A chart's members must be active portfolios at the chart's own level (founder, November 28).</summary>
        private static void CheckMembers(LedgerPartition partition, Guid parentId, IReadOnlyList<Guid> memberIds)
        {
            lock (partition.SyncRoot)
            {
                if (memberIds.Any(nodeId => partition.FindNode(nodeId) is not { NodeType: NodeType.Portfolio, NodeStatus: NodeStatus.Active } node || node.EdgeByChild?.ParentNodeId != parentId))
                {
                    throw new LedgerWriteException("A chart compares the portfolios at its own level.");
                }
            }
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "The ledger refused to share a person's accounts ({Status}): {Reason}. Logged again in an hour if it goes on.")]
        private static partial void LogRefused(ILogger logger, int status, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Couldn't start a person's live ledger; their page shows the notice. Logged again in an hour if it goes on.")]
        private static partial void LogStartFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't read a person's tenants; trying again every {Interval}. Logged again in an hour if it goes on.")]
        private static partial void LogTenantsUnread(ILogger logger, Exception exception, TimeSpan interval);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The ledger answered {Status} to v1/tenants/{TenantId}/me: no favorites shown there. Logged again in an hour if it goes on.")]
        private static partial void LogFavoritesRefused(ILogger logger, int status, Guid tenantId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The ledger answered {Status} to POST {Path}: {Detail}")]
        private static partial void LogWriteRefused(ILogger logger, int status, string path, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Stopped following tenant {TenantId} for a person; their page asks them to reload. Logged again in an hour if it goes on.")]
        private static partial void LogFollowStopped(ILogger logger, Exception exception, Guid tenantId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The ledger at {Server} can't be reached; pages say so until it answers. Logged again in an hour if it goes on.")]
        private static partial void LogUnreachable(ILogger logger, Uri? server);

        [LoggerMessage(Level = LogLevel.Information, Message = "The ledger at {Server} answers again.")]
        private static partial void LogAnswersAgain(ILogger logger, Uri? server);

        [LoggerMessage(Level = LogLevel.Debug, Message = "A person's live ledger stopped.")]
        private static partial void LogStopped(ILogger logger, Exception exception);

        private async Task StartAsync()
        {
            try
            {
                await this.MakeHouseholdAsync(this.stopping.Token);
                await this.ReconcileTenantsAsync(this.stopping.Token);
                this.Answered();
            }
            catch (LedgerSyncException exception)
            {
                // A refusal the person can't fix (426: the website and the ledger were built from different models).
                if (this.problems.ShouldLog($"refused:{(int)exception.StatusCode}"))
                {
                    LogRefused(this.logger, (int)exception.StatusCode, exception.Message);
                }

                throw new LedgerUnavailableException("Your accounts can't be shown right now. Reload the page in a few minutes.", exception);   // the reason is in the log
            }
            catch (HttpRequestException exception)
            {
                this.Unreachable();
                throw new LedgerUnavailableException("Your accounts can't be reached right now. Reload the page in a minute.", exception);   // the address is in the log
            }
            catch (Exception exception) when (exception is not (LedgerUnavailableException or MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException) && !this.stopping.IsCancellationRequested)
            {
                // Anything else (a timeout, a reply it can't read): the page shows the notice instead of the error page, and
                // the next page load starts again.  Logged in full once, since the person sees only the notice.
                if (this.problems.ShouldLog("start"))
                {
                    LogStartFailed(this.logger, exception);
                }

                throw new LedgerUnavailableException("Your accounts couldn't be loaded just now. Reload the page to try again.", exception);
            }

            lock (this.viewGate)
            {
                this.running.Add(this.WatchTenantsAsync());
            }
        }

        /// <summary>
        /// Makes the followed tenants the ones the ledger lists for the person: a snapshot of each new one (all at once),
        /// then follows it; a tenant no longer listed is dropped.  The view changes once, after.
        /// </summary>
        private async Task ReconcileTenantsAsync(CancellationToken cancellationToken)
        {
            var listed = await this.GetTenantsAsync(cancellationToken);
            Guid[] gone;
            lock (this.viewGate)
            {
                gone = [.. this.followers.Keys.Where(tenantId => !listed.Contains(tenantId))];
            }

            var joined = listed.Where(tenantId => !this.IsFollowed(tenantId)).Select(tenantId => new LedgerSyncClient(this.http, this.replica, tenantId, Tables, this.AuthorizeAsync, Json)).ToArray();
            var mine = joined.Select(client => this.GetMyUserIdAsync(client.TenantId, cancellationToken)).ToArray();
            await Task.WhenAll(joined.Select(client => client.SyncAsync(TimeSpan.Zero, cancellationToken)));
            var found = await Task.WhenAll(mine);
            if (joined.Length == 0 && gone.Length == 0 && this.tenantIds.Count > 0)
            {
                return;
            }

            lock (this.viewGate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var tenantId in gone)
                {
                    this.Drop(tenantId);
                }

                var known = new Dictionary<Guid, Guid>(this.myUserIds.Where(pair => listed.Contains(pair.Key)));
                foreach (var (tenantId, userId) in joined.Zip(found, (client, userId) => (client.TenantId, userId)))
                {
                    if (userId is { } id)
                    {
                        known[tenantId] = id;
                    }
                }

                this.myUserIds = known;
                foreach (var client in joined)
                {
                    var follower = new Follower(client, CancellationTokenSource.CreateLinkedTokenSource(this.stopping.Token));
                    this.followers[client.TenantId] = follower;
                    client.Synced += (_, _) => this.Refresh();
                    this.running.Add(this.FollowAsync(follower));
                }

                this.tenantIds = listed;
                this.view = listed.Count == 0 ? null : LedgerProjection.Project(listed, this.replica, this.myUserIds);
            }

            if (joined.Length > 0 || gone.Length > 0)
            {
                this.Changed?.Invoke();
            }
        }

        private bool IsFollowed(Guid tenantId)
        {
            lock (this.viewGate)
            {
                return this.followers.ContainsKey(tenantId);
            }
        }

        /// <summary>Stops following a tenant and forgets its rows (under the view's lock).</summary>
        private void Drop(Guid tenantId)
        {
            if (this.followers.Remove(tenantId, out var follower))
            {
                follower.Stopping.Cancel();
            }

            this.replica.DiscardPartition(tenantId);
        }

        /// <summary>Reads the person's tenants again from time to time, until stopped.  A failed read is tried again next time.</summary>
        private async Task WatchTenantsAsync()
        {
            while (!this.stopping.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(this.tenantRefresh, this.stopping.Token);
                    await this.ReconcileTenantsAsync(this.stopping.Token);
                    this.Answered();
                }
                catch (Exception) when (this.stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException)
                {
                    this.StopWith(exception, "Your sign-in has expired: reload the page to see your accounts as they are now.");
                    return;
                }
                catch (HttpRequestException)
                {
                    this.Unreachable();   // tried again next time; the pages keep what they have
                }
                catch (Exception exception)
                {
                    if (this.problems.ShouldLog("tenants"))
                    {
                        LogTenantsUnread(this.logger, exception, this.tenantRefresh);
                    }
                }
            }
        }

        /// <summary>
        /// The person's own user key in a tenant (what their favorites are keyed by), as the ledger tells them; null if it
        /// can't say.  Without it their dashboard shows no favorites, and nothing else is affected.
        /// </summary>
        private async Task<Guid?> GetMyUserIdAsync(Guid tenantId, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"v1/tenants/{tenantId}/me");
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if (this.problems.ShouldLog($"me:{(int)response.StatusCode}"))
                {
                    LogFavoritesRefused(this.logger, (int)response.StatusCode, tenantId);
                }

                return null;
            }

            return (await response.Content.ReadFromJsonAsync<MyUser>(Json, cancellationToken))?.UserId;
        }

        /// <summary>
        /// Asks the ledger for a household when the person has none: they have just signed up.  Asked once, as their pages
        /// start, so someone taken out of a household isn't given another while they watch.  A ledger that gives none (404), or
        /// not to them (403, 409), leaves them as they were.
        /// </summary>
        private async Task MakeHouseholdAsync(CancellationToken cancellationToken)
        {
            if ((await this.GetTenantsAsync(cancellationToken)).Count > 0)
            {
                return;
            }

            using var request = new HttpRequestMessage(HttpMethod.Put, "v1/me/household");
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode && response.StatusCode is not (System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Conflict))
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to v1/me/household.");
            }
        }

        private async Task<IReadOnlyList<Guid>> GetTenantsAsync(CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "v1/me/tenants");
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            using var response = await this.http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to v1/me/tenants.");
            }

            return await response.Content.ReadFromJsonAsync<Guid[]>(Json, cancellationToken) ?? [];
        }

        /// <summary>Signs a request in as the person: their access token to the ledger, from the site's token cache.</summary>
        private async ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // The scheme that signed the person in and holds their token: the site's default scheme is the cookie, which
            // Microsoft.Identity.Web can't take its settings from.
            var tokens = this.scope.ServiceProvider.GetRequiredService<ITokenAcquisition>();
            var token = await tokens.GetAccessTokenForUserAsync(this.ledgerScopes, authenticationScheme: OpenIdConnectDefaults.AuthenticationScheme, user: this.user);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        /// <summary>The tenant of the person's that holds a node, if any.</summary>
        private Guid? TenantOf(Guid nodeId)
        {
            IReadOnlyList<Guid> listed;
            lock (this.viewGate)
            {
                listed = this.tenantIds;
            }

            foreach (var tenantId in listed)
            {
                if (this.replica.FindPartition(tenantId) is { } partition)
                {
                    lock (partition.SyncRoot)
                    {
                        if (partition.FindNode(nodeId) is not null)
                        {
                            return tenantId;
                        }
                    }
                }
            }

            return null;
        }

        private bool HasArrived(Guid tenantId, Guid accountId, bool withBalance)
        {
            if (this.replica.FindPartition(tenantId) is not { } partition)
            {
                return false;
            }

            lock (partition.SyncRoot)
            {
                return partition.FindAccount(accountId) is { } account && (!withBalance || account.AccountFlows.Any(flow => flow.NetContributions != 0m));
            }
        }

        /// <summary>Waits briefly for what was written to arrive by the sync, so the page that follows already shows it.</summary>
        /// <summary>
        /// Waits until a write has reached the person's Replica, then projects the view again before returning, so the page
        /// that made the write reads it at once (the sync's own refresh may otherwise come a moment later).
        /// </summary>
        private async Task WaitUntilAsync(Func<bool> arrived, CancellationToken cancellationToken)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline && !arrived())
            {
                await Task.Delay(100, cancellationToken);
            }

            this.Refresh();
        }

        private bool Holds(Guid tenantId, Guid portfolioId)
        {
            if (this.replica.FindPartition(tenantId) is not { } partition)
            {
                return false;
            }

            lock (partition.SyncRoot)
            {
                return partition.FindPortfolio(portfolioId) is not null;
            }
        }

        /// <summary>
        /// A plan with each ticker it adds as the account's broker lists it.  One that isn't on the broker's list is Not Found
        /// (founder, December 27), asked before any row is written so a ticker refused leaves nothing behind.  Nothing new is
        /// added while the list can't be read.
        /// </summary>
        /// <exception cref="LedgerWriteException">A ticker isn't on the list, or the list can't be read.</exception>
        private async Task<HoldingsEditPlan> ListedAsync(HoldingsEditPlan plan, HoldingsEditContext context, CancellationToken cancellationToken)
        {
            var held = context.Holdings.Select(holding => NewPortfolios.Normalize(holding.Symbol)).ToHashSet(StringComparer.Ordinal);
            HashSet<string> listings = [];
            if (this.replica.FindPartition(plan.TenantId) is { } partition)
            {
                lock (partition.SyncRoot)
                {
                    foreach (var listing in partition.FindAccount(plan.AccountId)?.Institution?.Listings ?? [])
                    {
                        listings.UnionWith(listing.Asset.Node.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker).Select(symbol => NewPortfolios.Normalize(symbol.Code)));
                    }
                }
            }

            var found = new Dictionary<string, ListedSecurityAnswer>(StringComparer.OrdinalIgnoreCase);
            var asked = plan.Holdings.Where(holding => holding.Quantity > 0m).Select(holding => NewPortfolios.Normalize(holding.Ticker)).Where(ticker => !held.Contains(ticker) && !listings.Contains(ticker)).ToArray();
            foreach (var tickers in asked.Chunk(50))
            {
                // A share class is BRK-B on the list, and BRK.B to many people.
                var codes = string.Join(',', tickers.Concat(tickers.Select(ticker => ticker.Replace('.', '-'))).Distinct(StringComparer.Ordinal));
                using var request = new HttpRequestMessage(HttpMethod.Get, $"v1/tenants/{plan.TenantId}/securities?codes={Uri.EscapeDataString(codes)}");
                AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
                await this.AuthorizeAsync(request, cancellationToken);
                HttpResponseMessage response;
                try
                {
                    response = await this.http.SendAsync(request, cancellationToken);
                }
                catch (HttpRequestException exception)
                {
                    throw new LedgerWriteException(ListUnread, exception);
                }

                using (response)
                {
                    if (!response.IsSuccessStatusCode || !response.Headers.TryGetValues("Securities-Listed", out var counts) || counts.FirstOrDefault() is null or "0")
                    {
                        throw new LedgerWriteException(ListUnread);
                    }

                    foreach (var security in await response.Content.ReadFromJsonAsync<ListedSecurityAnswer[]>(Json, cancellationToken) ?? [])
                    {
                        found.TryAdd(security.Code.Replace('.', '-'), security);
                    }
                }
            }

            if (asked.Where(ticker => !found.ContainsKey(ticker.Replace('.', '-'))).ToArray() is { Length: > 0 } missing)
            {
                throw new LedgerWriteException($"{string.Join(", ", missing)}: Not Found.");
            }

            return plan with
            {
                Holdings =
                [
                    .. plan.Holdings.Select(holding => NewPortfolios.Normalize(holding.Ticker) is var ticker && asked.Contains(ticker) && found[ticker.Replace('.', '-')] is var listed
                        ? holding with { Ticker = listed.Code, Kind = listed.AssetType == nameof(AssetType.Fund) ? AssetType.Fund : AssetType.Equity }
                        : holding),
                ],
            };
        }

        private async Task PostAsync<T>(string path, T body, JsonSerializerOptions json, string failure, CancellationToken cancellationToken, bool tellsWhy = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: json) };
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await this.AuthorizeAsync(request, cancellationToken);
            HttpResponseMessage response;
            try
            {
                response = await this.http.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                throw new LedgerWriteException($"{failure}: your accounts can't be reached right now.", exception);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                    LogWriteRefused(this.logger, (int)response.StatusCode, path, detail);
                    throw new LedgerWriteException(response.StatusCode switch
                    {
                        System.Net.HttpStatusCode.Forbidden => $"{failure}: your sign-in doesn't allow changes. Sign out and in again.",
                        System.Net.HttpStatusCode.NotFound => $"{failure}: that household isn't one of yours.",
                        System.Net.HttpStatusCode.ServiceUnavailable => $"{failure}: the broker isn't answering. Try again in a minute.",
                        System.Net.HttpStatusCode.UnprocessableEntity when tellsWhy && ReasonsOf(detail) is { } reasons => $"{failure}: {reasons}",
                        _ => $"{failure}.",   // the status and the ledger's reason are in the log
                    });
                }
            }
        }

        /// <summary>
        /// Follows one tenant until stopped.  Network failures are retried by the client.  A tenant that no longer admits
        /// the person (404) is dropped, as if they had left it; any other refusal stops the whole ledger.
        /// </summary>
        private async Task FollowAsync(Follower follower)
        {
            try
            {
                await follower.Client.RunAsync(follower.Stopping.Token);
            }
            catch (Exception) when (follower.Stopping.IsCancellationRequested)
            {
                // Stopped: the person's pages have all closed, or they left the tenant.
            }
            catch (LedgerSyncException exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                lock (this.viewGate)
                {
                    this.Drop(follower.Client.TenantId);
                    this.tenantIds = [.. this.tenantIds.Where(tenantId => tenantId != follower.Client.TenantId)];
                    this.view = this.tenantIds.Count == 0 ? null : LedgerProjection.Project(this.tenantIds, this.replica, this.myUserIds);
                }

                this.Changed?.Invoke();
            }
            catch (Exception exception)
            {
                // An expired sign-in is routine and the person is told; an unreachable ledger is one line for everyone;
                // anything else is logged once, then once an hour.
                var signIn = exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException;
                if (exception is HttpRequestException)
                {
                    this.Unreachable();
                }
                else if (!signIn && this.problems.ShouldLog("follow"))
                {
                    LogFollowStopped(this.logger, exception, follower.Client.TenantId);
                }

                var notice = signIn
                    ? "Your sign-in has expired: reload the page to see your accounts as they are now."
                    : "Your accounts stopped updating: reload the page to see them as they are now.";
                this.StopWith(exception, notice);
            }
        }

        /// <summary>The ledger can't be reached: said once for everyone (then once an hour while it lasts), not per person or retry.</summary>
        private void Unreachable()
        {
            if (this.problems.ShouldLog("ledger"))
            {
                LogUnreachable(this.logger, this.http.BaseAddress);
            }
        }

        /// <summary>The ledger answered: if it couldn't be reached before, say once that it can again.</summary>
        private void Answered()
        {
            if (this.problems.Cleared("ledger"))
            {
                LogAnswersAgain(this.logger, this.http.BaseAddress);
            }
        }

        private void StopWith(Exception exception, string message)
        {
            LogStopped(this.logger, exception);
            this.problem = message;
            this.fail(this);
            this.Changed?.Invoke();
        }

        private void Refresh()
        {
            lock (this.viewGate)
            {
                this.view = this.tenantIds.Count == 0 ? null : LedgerProjection.Project(this.tenantIds, this.replica, this.myUserIds);
            }

            this.Changed?.Invoke();
        }

        /// <summary>The ledger's answer to "who am I in this tenant".</summary>
        private sealed record MyUser(Guid UserId);

        /// <summary>A tenant being followed: its sync client, and what stops it alone.</summary>
        private sealed record Follower(LedgerSyncClient Client, CancellationTokenSource Stopping);
    }
}
