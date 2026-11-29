using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtlasLedger.Model;
using AtlasLedger.Model.Replica;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Identity;

namespace TangentAtlas.Web.Ledger;

/// <summary>
/// Keeps each signed-in person's tenants live for the pages that show them.  One Replica per person, shared by every page
/// they have open and kept a few minutes after the last one closes (<see cref="LedgerOptions.KeepAlive"/>), so moving
/// between pages, or a page reconnecting, starts from what is already here.  The Replica is filled and kept current by
/// the ledger's generated sync client, one per tenant: a snapshot, then long polls for the rows changed since, each
/// request made with the person's own token (delegated Ledger.Read).  The ledger decides what they may see; the website
/// only asks for the tables its pages read.
/// </summary>
public sealed class LiveLedgers(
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
        ["Position", "EffectivePrice", "CurrencyRate", "AccountFlow", "AccountDay", "AccountStatistic", "Weight", "Symbol", "Institution", "Edge", "Portfolio", "PortfolioDay", "PortfolioStatistic", "Favorite", "Restriction", "Chart", "ChartMember", "Alert", "ModelThermostat"];

    /// <summary>The ledger's JSON: web names, enums as their names.</summary>
    internal static readonly JsonSerializerOptions Json = CreateJson();

    private readonly Lock gate = new();
    private readonly Dictionary<string, LiveLedger> ledgers = [];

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
        lock (gate)
        {
            if (!ledgers.TryGetValue(key, out var found) || found.IsStopped)
            {
                found = new LiveLedger(key, user, options.Scopes, options.TenantRefresh, httpClients.CreateClient(HttpClientName), scopes.CreateScope(), logger, Fail);
                ledgers[key] = found;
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
            Release(ledger);
            throw;
        }

        return new LiveLedgerLease(ledger, Release);
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            foreach (var ledger in ledgers.Values)
            {
                ledger.Stop();
            }

            ledgers.Clear();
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
        lock (gate)
        {
            if (--ledger.Leases > 0)
            {
                return;
            }

            generation = ++ledger.Generation;
            if (options.KeepAlive <= TimeSpan.Zero || !ledger.Ready.IsCompletedSuccessfully || ledger.Problem is not null)
            {
                Remove(ledger);
                return;
            }
        }

        _ = StopLaterAsync(ledger, generation);
    }

    private async Task StopLaterAsync(LiveLedger ledger, int generation)
    {
        await Task.Delay(options.KeepAlive).ConfigureAwait(false);
        lock (gate)
        {
            if (ledger.Leases == 0 && ledger.Generation == generation)
            {
                Remove(ledger);
            }
        }
    }

    /// <summary>A ledger that stopped following (its token refused, the ledger and the website out of step): the next page starts afresh.</summary>
    private void Fail(LiveLedger ledger)
    {
        lock (gate)
        {
            Remove(ledger);
        }
    }

    private void Remove(LiveLedger ledger)
    {
        if (ledgers.TryGetValue(ledger.Key, out var current) && ReferenceEquals(current, ledger))
        {
            ledgers.Remove(ledger.Key);
        }

        ledger.Stop();
    }

    /// <summary>
    /// One person's Replica of their tenants, kept current: a follower per tenant (the generated sync client), and the
    /// list of tenants read again every <see cref="LedgerOptions.TenantRefresh"/>, so a tenant the person joins appears on
    /// their pages, and one they leave goes, without a reload.
    /// </summary>
    internal sealed class LiveLedger
    {
        private readonly AtlasLedger.Model.Ledger replica = new();
        private readonly CancellationTokenSource stopping = new();
        private readonly HttpClient http;
        private readonly IServiceScope scope;
        private readonly ClaimsPrincipal user;
        private readonly IReadOnlyList<string> ledgerScopes;
        private readonly TimeSpan tenantRefresh;
        private readonly ILogger logger;
        private readonly Action<LiveLedger> fail;
        private readonly Lock viewGate = new();
        private readonly Dictionary<Guid, Follower> followers = [];
        private readonly List<Task> running = [];
        private IReadOnlyList<Guid> tenantIds = [];
        private Dictionary<Guid, Guid> myUserIds = [];
        private volatile LedgerView? view;
        private volatile string? problem;

        public LiveLedger(string key, ClaimsPrincipal user, IReadOnlyList<string> ledgerScopes, TimeSpan tenantRefresh, HttpClient http, IServiceScope scope, ILogger logger, Action<LiveLedger> fail)
        {
            Key = key;
            this.user = user;
            this.ledgerScopes = ledgerScopes;
            this.tenantRefresh = tenantRefresh;
            this.http = http;
            this.scope = scope;
            this.logger = logger;
            this.fail = fail;

            // On the thread pool, not under the caller's lock; and without the caller's context: the ledger outlives the
            // request that starts it, so nothing of that request (its HttpContext) should travel with its loops.
            using (ExecutionContext.SuppressFlow())
            {
                Ready = Task.Run(StartAsync);
            }
        }

        public event Action? Changed;

        public string Key { get; }

        /// <summary>Completes when every tenant has its first snapshot; fails with why it couldn't start.</summary>
        public Task Ready { get; }

        /// <summary>The pages' view; null if the person belongs to no tenant.</summary>
        public LedgerView? View => view;

        /// <summary>Why it stopped following the ledger, if it did: the view is then as it last was.</summary>
        public string? Problem => problem;

        public bool IsStopped => stopping.IsCancellationRequested;

        // Guarded by the owner's gate.
        public int Leases { get; set; }

        public int Generation { get; set; }

        public void Stop()
        {
            if (stopping.IsCancellationRequested)
            {
                return;
            }

            stopping.Cancel();
            Task[] tasks;
            lock (viewGate)
            {
                tasks = [.. running];
            }

            _ = Task.WhenAll(tasks).ContinueWith(_ => scope.Dispose(), TaskScheduler.Default);
        }

        private async Task StartAsync()
        {
            try
            {
                await ReconcileTenantsAsync(stopping.Token);
            }
            catch (LedgerSyncException exception)
            {
                throw new LedgerUnavailableException($"The ledger refused to share your accounts ({(int)exception.StatusCode}): {exception.Message}", exception);
            }
            catch (HttpRequestException exception)
            {
                throw new LedgerUnavailableException($"The ledger at {http.BaseAddress} can't be reached.", exception);
            }
            catch (Exception exception) when (exception is not (LedgerUnavailableException or MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException) && !stopping.IsCancellationRequested)
            {
                // Anything else (a timeout, a reply it can't read): the page shows the notice instead of the error page, and
                // the next page load starts again.  Logged in full, since the person sees only the notice.
                logger.LogError(exception, "Couldn't start a person's live ledger; their page shows the notice.");
                throw new LedgerUnavailableException("Your accounts couldn't be loaded just now. Reload the page to try again.", exception);
            }

            lock (viewGate)
            {
                running.Add(WatchTenantsAsync());
            }
        }

        /// <summary>
        /// Makes the followed tenants the ones the ledger lists for the person: a snapshot of each new one (all at once),
        /// then follows it; a tenant no longer listed is dropped.  The view changes once, after.
        /// </summary>
        private async Task ReconcileTenantsAsync(CancellationToken cancellationToken)
        {
            var listed = await GetTenantsAsync(cancellationToken);
            Guid[] gone;
            lock (viewGate)
            {
                gone = [.. followers.Keys.Where(tenantId => !listed.Contains(tenantId))];
            }

            var joined = listed.Where(tenantId => !IsFollowed(tenantId)).Select(tenantId => new LedgerSyncClient(http, replica, tenantId, Tables, AuthorizeAsync, Json)).ToArray();
            var mine = joined.Select(client => GetMyUserIdAsync(client.TenantId, cancellationToken)).ToArray();
            await Task.WhenAll(joined.Select(client => client.SyncAsync(TimeSpan.Zero, cancellationToken)));
            var found = await Task.WhenAll(mine);
            if (joined.Length == 0 && gone.Length == 0 && tenantIds.Count > 0)
            {
                return;
            }

            lock (viewGate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var tenantId in gone)
                {
                    Drop(tenantId);
                }

                var known = new Dictionary<Guid, Guid>(myUserIds.Where(pair => listed.Contains(pair.Key)));
                foreach (var (tenantId, userId) in joined.Zip(found, (client, userId) => (client.TenantId, userId)))
                {
                    if (userId is { } id)
                    {
                        known[tenantId] = id;
                    }
                }

                myUserIds = known;
                foreach (var client in joined)
                {
                    var follower = new Follower(client, CancellationTokenSource.CreateLinkedTokenSource(stopping.Token));
                    followers[client.TenantId] = follower;
                    client.Synced += (_, _) => Refresh();
                    running.Add(FollowAsync(follower));
                }

                tenantIds = listed;
                view = listed.Count == 0 ? null : LedgerProjection.Project(listed, replica, myUserIds);
            }

            if (joined.Length > 0 || gone.Length > 0)
            {
                Changed?.Invoke();
            }
        }

        private bool IsFollowed(Guid tenantId)
        {
            lock (viewGate)
            {
                return followers.ContainsKey(tenantId);
            }
        }

        /// <summary>Stops following a tenant and forgets its rows (under the view's lock).</summary>
        private void Drop(Guid tenantId)
        {
            if (followers.Remove(tenantId, out var follower))
            {
                follower.Stopping.Cancel();
            }

            replica.DiscardPartition(tenantId);
        }

        /// <summary>Reads the person's tenants again from time to time, until stopped.  A failed read is tried again next time.</summary>
        private async Task WatchTenantsAsync()
        {
            while (!stopping.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(tenantRefresh, stopping.Token);
                    await ReconcileTenantsAsync(stopping.Token);
                }
                catch (Exception) when (stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException)
                {
                    StopWith(exception, "Your sign-in has expired: reload the page to see your accounts as they are now.");
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogInformation(exception, "Couldn't read a person's tenants; trying again in {Interval}.", tenantRefresh);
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
            await AuthorizeAsync(request, cancellationToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The ledger answered {Status} to v1/tenants/{TenantId}/me: no favorites shown there.", (int)response.StatusCode, tenantId);
                return null;
            }

            return (await response.Content.ReadFromJsonAsync<MyUser>(Json, cancellationToken))?.UserId;
        }

        /// <summary>The ledger's answer to "who am I in this tenant".</summary>
        private sealed record MyUser(Guid UserId);

        private async Task<IReadOnlyList<Guid>> GetTenantsAsync(CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "v1/me/tenants");
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await AuthorizeAsync(request, cancellationToken);
            using var response = await http.SendAsync(request, cancellationToken);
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
            var tokens = scope.ServiceProvider.GetRequiredService<ITokenAcquisition>();
            var token = await tokens.GetAccessTokenForUserAsync(ledgerScopes, authenticationScheme: OpenIdConnectDefaults.AuthenticationScheme, user: user);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        /// <summary>
        /// What a new portfolio needs from each of the person's tenants that has a household to put it in, in the order the
        /// ledger lists them.
        /// </summary>
        public IReadOnlyList<NewPortfolioContext> NewPortfolioContexts()
        {
            IReadOnlyList<Guid> listed;
            Dictionary<Guid, Guid> mine;
            lock (viewGate)
            {
                (listed, mine) = (tenantIds, myUserIds);
            }

            return listed
                .Select(tenantId => replica.FindPartition(tenantId) is { } partition ? NewPortfolios.ContextOf(partition, tenantId, mine.TryGetValue(tenantId, out var me) ? me : null) : null)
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
            if (NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (NewPortfolios.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            var write = NewPortfolios.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            await PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new portfolio", cancellationToken);
            await PostAsync($"v1/tenants/{plan.TenantId}/events", write.Deposit, EventMessages.Options, "The portfolio is there, but its Play Money deposit wasn't taken", cancellationToken);

            // Its rows arrive by the sync; wait (briefly) so the page it opens already shows it.
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline && !Holds(plan.TenantId, write.PortfolioId, write.AccountId))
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
            TenantOf(nodeId) is { } tenantId ? NewPortfolioContexts().FirstOrDefault(context => context.TenantId == tenantId) : null;

        /// <summary>
        /// Writes a new Play Money account to the ledger as the person: its rows in one batch, then its starting balance;
        /// returns once the person's Replica has it.
        /// </summary>
        /// <returns>The new account's key.</returns>
        /// <exception cref="LedgerWriteException">The plan has problems, or the ledger refused it.</exception>
        public async Task<Guid> CreateAccountAsync(NewAccountPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (NewAccounts.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            var write = NewAccounts.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            await PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new account", cancellationToken);
            if (write.Balance is { } balance)
            {
                await PostAsync($"v1/tenants/{plan.TenantId}/events", balance, EventMessages.Options, "The account is there, but its balance wasn't taken", cancellationToken);
            }

            // Until the Replica has the account, and its balance if it was given one, so the page that follows shows both.
            await WaitUntilAsync(() => HasArrived(plan.TenantId, write.AccountId, write.Balance is not null), cancellationToken);
            return write.AccountId;
        }

        /// <summary>What editing an account's holdings needs; null if none of the person's tenants holds the account.</summary>
        public HoldingsEditContext? HoldingsEditContextOf(Guid accountId) =>
            TenantOf(accountId) is { } tenantId && replica.FindPartition(tenantId) is { } partition ? HoldingEdits.ContextOf(partition, tenantId, accountId) : null;

        /// <summary>
        /// Writes a Play Money account's holdings as the person wants them: rows for any new ticker, then the changes as one
        /// transaction; returns once the person's Replica has seen the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">The plan has problems, or the ledger refused it.</exception>
        public async Task EditHoldingsAsync(HoldingsEditPlan plan, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plan);
            if (HoldingsEditContextOf(plan.AccountId) is not { } context || context.TenantId != plan.TenantId)
            {
                throw new LedgerWriteException("That account isn't one of yours.");
            }

            if (HoldingEdits.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            var write = HoldingEdits.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            if (write.Rows.Operations.Count > 0)
            {
                await PostAsync($"v1/tenants/{plan.TenantId}/batch", write.Rows, Json, "The ledger didn't take the new tickers", cancellationToken);
            }

            if (write.Changes is { } changes)
            {
                await PostAsync($"v1/tenants/{plan.TenantId}/events", changes, EventMessages.Options, "The ledger didn't take the changes", cancellationToken);
                var before = context.Holdings.Select(holding => (holding.AssetId, holding.Quantity)).Append((Guid.Empty, context.Cash)).ToArray();
                await WaitUntilAsync(
                    () => HoldingsEditContextOf(plan.AccountId) is { } now && !now.Holdings.Select(holding => (holding.AssetId, holding.Quantity)).Append((Guid.Empty, now.Cash)).SequenceEqual(before),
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
            if (TenantOf(portfolioId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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

                row = new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = currency == Currencies.Dollar ? null : currency, PrimaryAccountId = portfolio.PrimaryAccountId, RowVersion = portfolio.RowVersion };
            }

            var script = new LedgerScript([NewPortfolios.UpdateRow("Portfolio", new { row.PortfolioId }, row)]);
            await PostAsync($"v1/tenants/{tenantId}/batch", script, Json, "The ledger didn't take the base currency", cancellationToken);
            await WaitUntilAsync(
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
            if (TenantOf(portfolioId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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

                row = new PortfolioDto { PortfolioId = portfolio.PortfolioId, ModelId = portfolio.ModelId, BaseCurrency = portfolio.BaseCurrency, PrimaryAccountId = accountId, RowVersion = portfolio.RowVersion };
            }

            var script = new LedgerScript([NewPortfolios.UpdateRow("Portfolio", new { row.PortfolioId }, row)]);
            await PostAsync($"v1/tenants/{tenantId}/batch", script, Json, "The ledger didn't take the primary brokerage account", cancellationToken);
            await WaitUntilAsync(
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
        /// Stars or unstars a member for the person (a portfolio, an account or a chart): a star puts it on their dashboard as
        /// a card, after the ones already there.  Favorites are the person's own, not the household's.  Returns once the
        /// person's Replica has the change.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their members, the ledger hasn't said who they are in its
        /// household, or the ledger refused it.</exception>
        public async Task SetFavoriteAsync(Guid nodeId, bool starred, CancellationToken cancellationToken)
        {
            if (TenantOf(nodeId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            Guid me;
            lock (viewGate)
            {
                if (!myUserIds.TryGetValue(tenantId, out me))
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

            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, starred ? "The ledger didn't take the star" : "The ledger didn't take the star off", cancellationToken);
            await WaitUntilAsync(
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
        /// Puts the person's stars in the order given (founder, November 28: the dashboard's cards dragged into place): each
        /// favorite whose place changed is written with its new one.  Returns once the person's Replica has them.
        /// </summary>
        /// <param name="nodeIds">The starred members, in the order wanted.</param>
        /// <exception cref="LedgerWriteException">The ledger hasn't said who they are, or it refused the change.</exception>
        public async Task SetFavoriteOrderAsync(IReadOnlyList<Guid> nodeIds, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(nodeIds);
            if (nodeIds.Count == 0 || TenantOf(nodeIds[0]) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
            {
                return;
            }

            Guid me;
            lock (viewGate)
            {
                if (!myUserIds.TryGetValue(tenantId, out me))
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
            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(operations), Json, "The ledger didn't take the cards' order", cancellationToken);
            await WaitUntilAsync(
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
            if (NewPortfolioContexts().FirstOrDefault(context => context.TenantId == plan.TenantId) is not { } context || replica.FindPartition(plan.TenantId) is not { } partition)
            {
                throw new LedgerWriteException("That household isn't one of yours.");
            }

            if (Charts.Problems(plan, context) is { Count: > 0 } problems)
            {
                throw new LedgerWriteException(string.Join(" ", problems));
            }

            CheckMembers(partition, plan.ParentId, plan.MemberIds);
            var (chartId, rows) = Charts.Build(plan, context, DateTimeOffset.UtcNow, () => Guid.CreateVersion7());
            await PostAsync($"v1/tenants/{plan.TenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the new chart", cancellationToken);
            await WaitUntilAsync(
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
            if (TenantOf(chartId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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
            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the chart's members", cancellationToken);
            await WaitUntilAsync(
                () =>
                {
                    lock (partition.SyncRoot)
                    {
                        return partition.FindNode(chartId)?.ChartMembersByChart.OrderBy(member => member.Position).Select(member => member.NodeId).SequenceEqual(wanted) == true;
                    }
                },
                cancellationToken);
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

        /// <summary>
        /// Remembers the window a chart shows (founder, November 28: "we should remember the window settings for the chart"),
        /// on the chart, for everyone who opens it.  Returns once the person's Replica has it.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their charts, or the ledger refused it.</exception>
        public async Task SetChartPeriodAsync(Guid chartId, ChartPeriod period, CancellationToken cancellationToken)
        {
            if (TenantOf(chartId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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

            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, "The ledger didn't take the chart's window", cancellationToken);
            await WaitUntilAsync(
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
        /// each holding removed a line of zero (sold at the next rebalance).  Returns once the person's Replica has them.
        /// </summary>
        /// <exception cref="LedgerWriteException">Not one of their portfolios, its model can't take lines (a parent's, or a
        /// personal index), or the ledger refused it.</exception>
        public async Task CommitModelAsync(Guid portfolioId, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(added);
            ArgumentNullException.ThrowIfNull(removed);
            if (TenantOf(portfolioId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That portfolio isn't one of yours.");
            }

            var model = LedgerProjection.FindPortfolio(View, portfolioId)?.Model;
            if (ModelChanges.Problem(model) is { } problem)
            {
                throw new LedgerWriteException(problem);
            }

            IReadOnlyList<LedgerScriptOperation> rows;
            lock (partition.SyncRoot)
            {
                rows = ModelChanges.Build(model!, added, removed, ModelChanges.ListingsOf(partition), () => Guid.CreateVersion7());
            }

            if (rows.Count == 0)
            {
                return;
            }

            var before = model!.Lines.Select(line => (line.AssetId, line.Fraction)).ToHashSet();
            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(rows), Json, "The ledger didn't take the model's changes", cancellationToken);
            await WaitUntilAsync(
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
        /// What the portfolio page's search looks through, for a portfolio: the household's securities listed in a currency
        /// (the portfolio's base currency, the currency its accounts trade in), largest holding first.  The full US list comes
        /// with the ledger's ticker list (model-lines-design.md §8, step 2).  Empty if the portfolio isn't the person's.
        /// </summary>
        public IReadOnlyList<SecurityChoice> SecurityChoicesOf(Guid portfolioId, string currency)
        {
            if (TenantOf(portfolioId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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
            if (TenantOf(nodeId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
            {
                throw new LedgerWriteException("That isn't one of yours.");
            }

            Guid? me;
            lock (viewGate)
            {
                me = myUserIds.TryGetValue(tenantId, out var userId) ? userId : null;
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

            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript(operations), Json, "The ledger didn't take the delete", cancellationToken);
            await WaitUntilAsync(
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
            if (TenantOf(portfolioId) is not { } tenantId || replica.FindPartition(tenantId) is not { } partition)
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

            await PostAsync($"v1/tenants/{tenantId}/batch", new LedgerScript([operation]), Json, restricted ? "The ledger didn't take the restriction" : "The ledger didn't lift the restriction", cancellationToken);
            await WaitUntilAsync(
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
        /// The ledger's US list, searched (a query) or looked up (tickers), as securities a portfolio can hold: each offered
        /// in the portfolio's currency (a Play Money portfolio's are the Play Money listings, which take the real one's
        /// market data).  Empty while the ledger's list isn't loaded.
        /// </summary>
        /// <exception cref="LedgerUnavailableException">The ledger didn't answer.</exception>
        public async Task<IReadOnlyList<SecurityChoice>> ListedSecuritiesAsync(Guid portfolioId, string? query, IReadOnlyList<string>? codes, string currency, CancellationToken cancellationToken)
        {
            if (TenantOf(portfolioId) is not { } tenantId)
            {
                return [];
            }

            var path = codes is { Count: > 0 }
                ? $"v1/tenants/{tenantId}/securities?codes={Uri.EscapeDataString(string.Join(',', codes))}"
                : $"v1/tenants/{tenantId}/securities?q={Uri.EscapeDataString(query ?? "")}&take=20";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await AuthorizeAsync(request, cancellationToken);
            using var response = await http.SendAsync(request, cancellationToken);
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
                    security.Exchange)),
            ];
        }

        /// <summary>The tenant of the person's that holds a node, if any.</summary>
        private Guid? TenantOf(Guid nodeId)
        {
            IReadOnlyList<Guid> listed;
            lock (viewGate)
            {
                listed = tenantIds;
            }

            foreach (var tenantId in listed)
            {
                if (replica.FindPartition(tenantId) is { } partition)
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
            if (replica.FindPartition(tenantId) is not { } partition)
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

            Refresh();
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
            await AuthorizeAsync(request, cancellationToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
            }

            return await response.Content.ReadFromJsonAsync<MarketHistoryAnswer>(Json, cancellationToken)
                ?? throw new LedgerUnavailableException("The ledger's market history was empty.");
        }

        private bool Holds(Guid tenantId, Guid portfolioId, Guid accountId)
        {
            if (replica.FindPartition(tenantId) is not { } partition)
            {
                return false;
            }

            lock (partition.SyncRoot)
            {
                return partition.FindPortfolio(portfolioId) is not null && partition.FindAccount(accountId) is { } account && account.AccountFlows.Any();
            }
        }

        private async Task PostAsync<T>(string path, T body, JsonSerializerOptions json, string failure, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: json) };
            AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
            await AuthorizeAsync(request, cancellationToken);
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                throw new LedgerWriteException($"{failure}: the ledger can't be reached.", exception);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                    logger.LogWarning("The ledger answered {Status} to POST {Path}: {Detail}", (int)response.StatusCode, path, detail);
                    throw new LedgerWriteException(response.StatusCode switch
                    {
                        System.Net.HttpStatusCode.Forbidden => $"{failure}: your sign-in doesn't allow changes. Sign out and in again.",
                        System.Net.HttpStatusCode.NotFound => $"{failure}: that household isn't one of yours.",
                        _ => $"{failure} ({(int)response.StatusCode}).",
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
                lock (viewGate)
                {
                    Drop(follower.Client.TenantId);
                    tenantIds = [.. tenantIds.Where(tenantId => tenantId != follower.Client.TenantId)];
                    view = tenantIds.Count == 0 ? null : LedgerProjection.Project(tenantIds, replica, myUserIds);
                }

                Changed?.Invoke();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Stopped following tenant {TenantId} for a person.", follower.Client.TenantId);
                StopWith(exception, exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException
                    ? "Your sign-in has expired: reload the page to see your accounts as they are now."
                    : "Your accounts stopped updating: reload the page to see them as they are now.");
            }
        }

        private void StopWith(Exception exception, string message)
        {
            logger.LogDebug(exception, "A person's live ledger stopped.");
            problem = message;
            fail(this);
            Changed?.Invoke();
        }

        private void Refresh()
        {
            lock (viewGate)
            {
                view = tenantIds.Count == 0 ? null : LedgerProjection.Project(tenantIds, replica, myUserIds);
            }

            Changed?.Invoke();
        }

        /// <summary>A tenant being followed: its sync client, and what stops it alone.</summary>
        private sealed record Follower(LedgerSyncClient Client, CancellationTokenSource Stopping);
    }
}

/// <summary>A page's hold on the person's live ledger: its view, and a signal when the view changes.</summary>
public sealed class LiveLedgerLease : IDisposable
{
    private readonly LiveLedgers.LiveLedger ledger;
    private readonly Action<LiveLedgers.LiveLedger> release;
    private int disposed;

    internal LiveLedgerLease(LiveLedgers.LiveLedger ledger, Action<LiveLedgers.LiveLedger> release)
    {
        this.ledger = ledger;
        this.release = release;
        ledger.Changed += OnChanged;
    }

    /// <summary>Raised, on a thread of the ledger's, when the view or the problem changes.</summary>
    public event Action? Changed;

    /// <summary>The person's accounts as they are now; null if they belong to no tenant.</summary>
    public LedgerView? View => ledger.View;

    /// <summary>Why the view stopped updating, if it did.</summary>
    public string? Problem => ledger.Problem;

    /// <summary>What a new portfolio needs from each of the person's households.</summary>
    public IReadOnlyList<NewPortfolioContext> NewPortfolioContexts() => ledger.NewPortfolioContexts();

    /// <summary>The raw market history of some tickers, as the person; see <see cref="LiveLedgers.LiveLedger.GetMarketHistoryAsync"/>.</summary>
    public Task<MarketHistoryAnswer> GetMarketHistoryAsync(Guid tenantId, IReadOnlyList<string> tickers, CancellationToken cancellationToken) => ledger.GetMarketHistoryAsync(tenantId, tickers, cancellationToken);

    /// <summary>Writes a new portfolio as the person; see <see cref="LiveLedgers.LiveLedger.CreatePortfolioAsync"/>.</summary>
    public Task<Guid> CreatePortfolioAsync(NewPortfolioPlan plan, CancellationToken cancellationToken) => ledger.CreatePortfolioAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.NewPortfolioContextOf"/>
    public NewPortfolioContext? NewPortfolioContextOf(Guid nodeId) => ledger.NewPortfolioContextOf(nodeId);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CreateAccountAsync"/>
    public Task<Guid> CreateAccountAsync(NewAccountPlan plan, CancellationToken cancellationToken) => ledger.CreateAccountAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.HoldingsEditContextOf"/>
    public HoldingsEditContext? HoldingsEditContextOf(Guid accountId) => ledger.HoldingsEditContextOf(accountId);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.EditHoldingsAsync"/>
    public Task EditHoldingsAsync(HoldingsEditPlan plan, CancellationToken cancellationToken) => ledger.EditHoldingsAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetBaseCurrencyAsync"/>
    public Task SetBaseCurrencyAsync(Guid portfolioId, string currency, CancellationToken cancellationToken) => ledger.SetBaseCurrencyAsync(portfolioId, currency, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetRestrictedAsync"/>
    public Task SetRestrictedAsync(Guid portfolioId, string scheme, string code, bool restricted, CancellationToken cancellationToken) =>
        ledger.SetRestrictedAsync(portfolioId, scheme, code, restricted, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CloseAsync"/>
    public Task CloseAsync(Guid nodeId, CancellationToken cancellationToken) => ledger.CloseAsync(nodeId, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.ListedSecuritiesAsync"/>
    public Task<IReadOnlyList<SecurityChoice>> ListedSecuritiesAsync(Guid portfolioId, string? query, IReadOnlyList<string>? codes, string currency, CancellationToken cancellationToken) =>
        ledger.ListedSecuritiesAsync(portfolioId, query, codes, currency, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetFavoriteAsync"/>
    public Task SetFavoriteAsync(Guid nodeId, bool starred, CancellationToken cancellationToken) => ledger.SetFavoriteAsync(nodeId, starred, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CreateChartAsync"/>
    public Task<Guid> CreateChartAsync(NewChartPlan plan, CancellationToken cancellationToken) => ledger.CreateChartAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetChartMembersAsync"/>
    public Task SetChartMembersAsync(Guid chartId, IReadOnlyList<Guid> memberIds, CancellationToken cancellationToken) => ledger.SetChartMembersAsync(chartId, memberIds, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetFavoriteOrderAsync"/>
    public Task SetFavoriteOrderAsync(IReadOnlyList<Guid> nodeIds, CancellationToken cancellationToken) => ledger.SetFavoriteOrderAsync(nodeIds, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetChartPeriodAsync"/>
    public Task SetChartPeriodAsync(Guid chartId, ChartPeriod period, CancellationToken cancellationToken) => ledger.SetChartPeriodAsync(chartId, period, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CommitModelAsync"/>
    public Task CommitModelAsync(Guid portfolioId, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, CancellationToken cancellationToken) =>
        ledger.CommitModelAsync(portfolioId, added, removed, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SecurityChoicesOf"/>
    public IReadOnlyList<SecurityChoice> SecurityChoicesOf(Guid portfolioId, string currency) => ledger.SecurityChoicesOf(portfolioId, currency);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetPrimaryAccountAsync"/>
    public Task SetPrimaryAccountAsync(Guid portfolioId, Guid? accountId, CancellationToken cancellationToken) => ledger.SetPrimaryAccountAsync(portfolioId, accountId, cancellationToken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            ledger.Changed -= OnChanged;
            release(ledger);
        }
    }

    private void OnChanged() => Changed?.Invoke();
}

/// <summary>A security on the ledger's US list, as it answers.</summary>
public sealed record ListedSecurityAnswer(string Code, string Name, string AssetType, string Exchange, string Currency);
