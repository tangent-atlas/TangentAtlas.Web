// <copyright file="StandInLedger.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using AtlasLedger.Model;

/// <summary>
/// A stand-in for the ledger's sync feed: a tenant holding the Joe 10 paper account (two holdings and cash), and
/// optionally another tenant first.  It answers the generated sync client as the ledger does: a snapshot first, then
/// what changed since (<see cref="Publish"/>), long polling while nothing has.
/// </summary>
public sealed class StandInLedger : HttpMessageHandler
{
    public const string Tenant = "4a6f6531-3020-7061-7065-720000000001";
    public const string Account = "1f6ff65f-711f-8986-a0c0-e238561bf4b6";
    public const string Aapl = "a392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    public const string Broker = "d392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    public const string Dollar = "c392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    public const string OtherTenant = "0f0f0f0f-0000-0000-0000-00000000000a";

    public const string OtherAccount = "0f0f0f0f-0000-0000-0000-00000000000b";

    /// <summary>The person's user key in the Joe 10's tenant.</summary>
    public const string MyUserId = "5a000000-0000-0000-0000-0000000000a1";

    public static readonly Guid Epoch = Guid.Parse("00000000-0000-0000-0000-0000000e0c40");

    public static readonly JsonSerializerOptions Json = CreateJson();

    private const string Msft = "b392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    private const string Model = "e392f7e0-339b-83d7-b1ff-bf8b60012fb7";

    private readonly Lock gate = new();
    private readonly List<(long Sequence, Guid TenantId, LedgerSyncChanges Changes)> published = [];
    private TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long sequence = 100;

    public bool IsMember { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the person's household is as the ledger makes it for someone new: empty.</summary>
    public bool IsNew { get; set; }

    /// <summary>Gets or sets a value indicating whether the Joe 10's tenant no longer admits the person: its feed answers 404 (as the ledger does to a non-member).</summary>
    public bool IsRevoked { get; set; }

    /// <summary>Gets or sets a value indicating whether the person also belongs to another tenant, listed first (as the walkthrough's sample firm is in production).</summary>
    public bool AlsoInAnotherTenant { get; set; }

    /// <summary>Gets or sets what the person's tenant list fails with, if anything: a timeout, as after the page was left idle.</summary>
    public Exception? TenantsFailWith { get; set; }

    public List<string> Requests { get; } = [];

    /// <summary>Gets or sets how many times the market history was asked for.</summary>
    public int MarketRequests { get; set; }

    /// <summary>Gets what the website wrote, in order: each POST's path and body.</summary>
    public List<(string Path, string Body)> Writes { get; } = [];

    /// <summary>Gets or sets why the next holdings are refused, as the ledger answers it; null to take them.</summary>
    public string? HoldingsRefusal { get; set; }

    /// <summary>Gets or sets a value indicating whether the US list hasn't loaded.</summary>
    public bool IsListUnread { get; set; }

    /// <summary>Gets or sets a value indicating whether whether the person has starred the Joe 10 portfolio.</summary>
    public bool IsStarred { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the accounts' broker doesn't answer: an opening balance is refused with 503.</summary>
    public bool IsBrokerDown { get; set; }

    /// <summary>Gets or sets a value indicating whether whether the ledger has measured the Joe 10 portfolio yet (its statistics exist after its first close).</summary>
    public bool IsPortfolioMeasured { get; set; } = true;

    /// <summary>Gets what the ledger answers about public profiles and the leaderboard: a path (after /v1/) and its JSON; any other is 404.</summary>
    public Dictionary<string, string> Community { get; } = [];

    /// <summary>Gets or sets what the ledger answers to a change to them (a PUT or a DELETE); 404 until set.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage>? OnCommunityChange { get; set; }

    public static PositionDto Holding(Guid account, Guid asset, AssetType type, decimal quantity, string currency = "USD") => new()
    {
        AccountId = account,
        AssetId = asset,
        AssetType = type,
        Quantity = quantity,
        QuantityFactor = 1m,
        PriceFactor = 1m,
        QuoteCurrency = currency,
        LastEffectiveTime = DateTimeOffset.Parse("2026-11-13T21:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Wakes the waiting long polls, as a commit would (they answer with whatever is now true).</summary>
    public void Wake()
    {
        TaskCompletionSource answered;
        lock (this.gate)
        {
            answered = this.next;
            this.next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        answered.TrySetResult();
    }

    /// <summary>Commits a change to a tenant: the next sync after it brings it, and a waiting long poll answers.</summary>
    public void Publish(Guid tenantId, LedgerSyncChanges changes)
    {
        TaskCompletionSource answered;
        lock (this.gate)
        {
            this.published.Add((++this.sequence, tenantId, changes));
            answered = this.next;
            this.next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        answered.TrySetResult();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        lock (this.Requests)
        {
            this.Requests.Add(path);
        }

        if (request.Headers.Authorization?.ToString() != "Bearer the-persons-token")
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (request.Method == HttpMethod.Post)
        {
            return await this.WriteAsync(request, cancellationToken);
        }

        if (request.Method == HttpMethod.Put || request.Method == HttpMethod.Delete)
        {
            return this.OnCommunityChange?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (this.Community.TryGetValue(path["/v1/".Length..], out var answered))
        {
            return Ok(answered);
        }

        if (request.RequestUri.AbsolutePath == "/v1/me/tenants")
        {
            if (this.TenantsFailWith is { } failure)
            {
                throw failure;
            }

            return Ok(!this.IsMember ? "[]" : this.AlsoInAnotherTenant ? $"[\"{OtherTenant}\",\"{Tenant}\"]" : $"[\"{Tenant}\"]");
        }

        // Who the person is in a tenant: their own user key (in the Joe 10's tenant only; elsewhere they have no favorites).
        var me = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/me$");
        if (me.Success)
        {
            return me.Groups[1].Value == Tenant ? Ok($"{{\"userId\":\"{MyUserId}\"}}") : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        // The US list: a few securities, searched by ticker or name, or looked up by ticker.
        var securities = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/securities$");
        if (securities.Success)
        {
            var listed = new[]
            {
                new { code = "MSFT", name = "Microsoft Corporation", assetType = "Equity", exchange = "NASDAQ", currency = "USD" },
                new { code = "AAPL", name = "Apple Inc", assetType = "Equity", exchange = "NASDAQ", currency = "USD" },
                new { code = "ABNB", name = "Airbnb Inc", assetType = "Equity", exchange = "NASDAQ", currency = "USD" },
                new { code = "SPY", name = "SPDR S&P 500 ETF Trust", assetType = "Fund", exchange = "NYSE ARCA", currency = "USD" },
            };
            var parameters = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var codes = (parameters["codes"] ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
            var q = (parameters["q"] ?? string.Empty).Trim();
            var found = codes.Length > 0
                ? listed.Where(security => codes.Contains(security.code, StringComparer.OrdinalIgnoreCase))
                : listed.Where(security => q.Length > 0 && (security.code.StartsWith(q, StringComparison.OrdinalIgnoreCase) || security.name.Contains(q, StringComparison.OrdinalIgnoreCase)));
            var answer = Ok(JsonSerializer.Serialize(found.ToArray(), Json));
            answer.Headers.Add("Securities-Listed", (this.IsListUnread ? 0 : listed.Length).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return answer;
        }

        // Fundamentals (made up): MSFT has some, every other ticker none.
        var fundamentals = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/securities/([^/]+)/fundamentals$");
        if (fundamentals.Success)
        {
            return fundamentals.Groups[2].Value != "MSFT"
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : Ok(JsonSerializer.Serialize(
                    new
                    {
                        ticker = "MSFT",
                        currency = "USD",
                        sector = "Technology",
                        industry = "Software",
                        headOffice = "Springfield, IL, United States",
                        marketCapitalization = 2_345_678_901_234m,
                        sharesOutstanding = 7_430_000_000m,
                        priceEarningsRatio = 31.25m,
                        dividendYield = 0.0075m,
                        fiftyTwoWeekLow = 344.79m,
                        fiftyTwoWeekHigh = 468.35m,
                        nextEarnings = new DateOnly(2027, 1, 28),
                    },
                    Json));
        }

        // Market history: five years and a quarter of weekday closes for any ticker but NOPE, and the risk-free rate.
        var market = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/market/history$");
        if (market.Success)
        {
            lock (this.Requests)
            {
                this.MarketRequests++;
            }

            var asked = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["tickers"]!.Split(',');
            var through = new DateOnly(2026, 11, 20);
            var from = through.AddYears(-5).AddMonths(-3);
            var days = Enumerable.Range(0, through.DayNumber - from.DayNumber + 1).Select(from.AddDays).Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToArray();
            var answer = new
            {
                from,
                through,
                tickers = asked.Where(ticker => ticker != "NOPE").Select(ticker => new
                {
                    ticker,
                    closes = days.Select((day, index) => new { date = day, close = 400m + (index % 7) - (index % 3) + (index / 50m) }),
                    dividends = Array.Empty<object>(),
                    splits = Array.Empty<object>(),
                }),
                riskFreeRates = new[] { new { date = from, rate = 0.04m } },
                missing = asked.Where(ticker => ticker == "NOPE").ToDictionary(ticker => ticker, _ => "Its history couldn't be had from the market data vendor."),
            };
            return Ok(JsonSerializer.Serialize(answer, Json));
        }

        var match = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/changes$");
        if (!match.Success || request.Headers.GetValues("Bellerophon-Model-Fingerprint").Single() != AtlasLedger.Model.Ledger.Fingerprint)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var tenantId = Guid.Parse(match.Groups[1].Value);
        if (this.IsRevoked && tenantId == Guid.Parse(Tenant))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var since = long.Parse(query["since"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        if (since == 0 || query["epoch"] != Epoch.ToString())
        {
            return Ok(JsonSerializer.Serialize(new LedgerSyncResponse { Epoch = Epoch, Through = this.sequence, Reset = true, Tables = Only(this.Snapshot(tenantId), query["tables"]) }, Json));
        }

        var waitUntil = DateTimeOffset.UtcNow.AddSeconds(int.Parse(query["wait"] ?? "0", System.Globalization.CultureInfo.InvariantCulture));
        while (true)
        {
            Task changed;
            if (this.IsRevoked && tenantId == Guid.Parse(Tenant))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            lock (this.gate)
            {
                // The changes go out in order, one commit per answer, as the ledger's would: answering with only the latest
                // would skip an earlier commit when two land between polls (a new portfolio's rows, then its deposit), and the
                // replica would get the deposit's flow for an account it never received.
                var first = this.published.FirstOrDefault(item => item.Sequence > since && item.TenantId == tenantId);
                if (first.Changes is not null || DateTimeOffset.UtcNow >= waitUntil)
                {
                    return Ok(JsonSerializer.Serialize(new LedgerSyncResponse { Epoch = Epoch, Through = first.Changes is null ? this.sequence : first.Sequence, Tables = Only(first.Changes ?? new(), query["tables"]) }, Json));
                }

                changed = this.next.Task;
            }

            await Task.WhenAny(changed, Task.Delay(waitUntil - DateTimeOffset.UtcNow, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static HttpResponseMessage Ok(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static JsonSerializerOptions CreateJson()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return json;
    }

    private static LedgerSyncTable<T> Rows<T>(params T[] rows) => new() { Rows = rows };

    /// <summary>
    /// Only the tables the sync asked for, as the ledger answers: a table the website doesn't ask for never reaches its
    /// Replica (a write to it would be waited for in vain), so the stand-in mustn't send it either.
    /// </summary>
    private static LedgerSyncChanges Only(LedgerSyncChanges changes, string? tables)
    {
        if (tables is null)
        {
            return changes;
        }

        var asked = tables.Split(',').ToHashSet(StringComparer.Ordinal);
        var only = new LedgerSyncChanges();
        foreach (var property in typeof(LedgerSyncChanges).GetProperties().Where(property => property.CanWrite && asked.Contains(property.Name)))
        {
            property.SetValue(only, property.GetValue(changes));
        }

        return only;
    }

    /// <summary>
    /// Takes a write as the ledger would from a member with Ledger.Write: a batch of inserted rows (the tree's and the
    /// model's tables come back by the sync), an account's opening balance (its net contributions come back) or holdings, or
    /// the clearing of a failed trade (the trade goes).  It takes no events: the ledger takes those only from tools.
    /// </summary>
    private async Task<HttpResponseMessage> WriteAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        lock (this.Writes)
        {
            this.Writes.Add((request.RequestUri!.AbsolutePath, body));
        }

        var match = System.Text.RegularExpressions.Regex.Match(request.RequestUri!.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/(batch|accounts/([0-9a-f-]{36})/(opening-balance|holdings|open)|failed-trades/([0-9a-f-]{36})/clear)$");
        if (!match.Success || match.Groups[1].Value != Tenant)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var tenantId = Guid.Parse(Tenant);
        using var document = JsonDocument.Parse(body);
        if (match.Groups[5].Success)
        {
            // The ledger discards a cleared trade.
            this.Publish(tenantId, new LedgerSyncChanges { TradeAllocation = new() { Deleted = [new TradeAllocationDto { TradeAllocationId = Guid.Parse(match.Groups[5].Value) }] } });
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (match.Groups[4].Value is "opening-balance" or "open" && this.IsBrokerDown)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        if (match.Groups[4].Value == "open")
        {
            // The Play Money Brokerage opens the account, empty, and answers its number.
            return Ok(JsonSerializer.Serialize(new { accountNumber = "PAPER-000001", name = "Opened" }, Json));
        }

        if (match.Groups[4].Value == "holdings" && this.HoldingsRefusal is { } reason)
        {
            this.HoldingsRefusal = null;
            return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent(JsonSerializer.Serialize(new TransactionResult(Guid.NewGuid(), TransactionStatus.Refused, null, [reason]), Json), Encoding.UTF8, "application/json") };
        }

        if (match.Groups[3].Success)
        {
            // An opening balance comes back as its account's net contributions, in Play Money; holdings are taken without
            // changing what the person sees.
            if (match.Groups[4].Value == "opening-balance")
            {
                var opening = JsonSerializer.Deserialize<OpeningBalanceRequest>(body, Json)!;
                this.Publish(tenantId, new LedgerSyncChanges { AccountFlow = Rows(new AccountFlowDto { AccountId = Guid.Parse(match.Groups[3].Value), Currency = "PMD", NetContributions = opening.Amount }) });
            }
            else if (JsonSerializer.Deserialize<HoldingsChangeRequest>(body, Json) is { Cash: { } cash, Holdings.Count: 0 } && Guid.Parse(match.Groups[3].Value) != Guid.Parse(Account))
            {
                // A new brokerage account's cash, put in at the Brokerage, comes back as its net contributions.
                this.Publish(tenantId, new LedgerSyncChanges { AccountFlow = Rows(new AccountFlowDto { AccountId = Guid.Parse(match.Groups[3].Value), Currency = "PMD", NetContributions = cash }) });
            }

            return Ok(JsonSerializer.Serialize(new TransactionResult(Guid.NewGuid(), TransactionStatus.Committed, this.sequence, []), Json));
        }

        T[] Of<T>(string table) => [
            .. document.RootElement.GetProperty("operations").EnumerateArray()
            .Where(operation => operation.GetProperty("table").GetString() == table && operation.GetProperty("action").GetString() != "Delete")
            .Select(operation => operation.GetProperty("row").Deserialize<T>(Json)!),
        ];

        // A delete names its row by key (the site deletes favorites, restrictions and a chart's members): it comes back as the
        // row deleted.
        T[] Deleted<T>(string table) => [
            .. document.RootElement.GetProperty("operations").EnumerateArray()
            .Where(operation => operation.GetProperty("table").GetString() == table && operation.GetProperty("action").GetString() == "Delete")
            .Select(operation => operation.GetProperty("key").Deserialize<T>(Json)!),
        ];
        var unstarred = Deleted<FavoriteDto>("Favorite");
        this.Publish(tenantId, new LedgerSyncChanges
        {
            Node = Rows(Of<NodeDto>("Node")),
            Model = Rows(Of<ModelDto>("Model")),
            IndexModel = Rows(Of<IndexModelDto>("IndexModel")),
            Weight = Rows(Of<WeightDto>("Weight")),
            Portfolio = Rows(Of<PortfolioDto>("Portfolio")),
            Account = Rows(Of<AccountDto>("Account")),
            Edge = Rows(Of<EdgeDto>("Edge")),
            Favorite = new() { Rows = Of<FavoriteDto>("Favorite"), Deleted = unstarred },
            Restriction = new() { Rows = Of<RestrictionDto>("Restriction"), Deleted = Deleted<RestrictionDto>("Restriction") },
            Chart = new() { Rows = Of<ChartDto>("Chart") },
            Alert = new() { Rows = Of<AlertDto>("Alert") },
            ChartMember = new() { Rows = Of<ChartMemberDto>("ChartMember"), Deleted = Deleted<ChartMemberDto>("ChartMember") },
            Symbol = Rows(Of<SymbolDto>("Symbol")),
            Asset = Rows(Of<AssetDto>("Asset")),
            UserSetting = Rows(Of<UserSettingDto>("UserSetting")),
        });
        return Ok("[]");
    }

    private LedgerSyncChanges Snapshot(Guid tenantId)
    {
        if (tenantId == Guid.Parse(OtherTenant))
        {
            return new LedgerSyncChanges
            {
                Node = Rows(new NodeDto { NodeId = Guid.Parse(OtherAccount), DisplayName = "Smith Trust", FullName = "Smith Trust", NodeType = NodeType.Account }),
                Account = Rows(new AccountDto { AccountId = Guid.Parse(OtherAccount), AccountType = AccountType.Brokerage }),
            };
        }

        if (this.IsNew)
        {
            return new LedgerSyncChanges
            {
                Node = Rows(
                    new NodeDto { NodeId = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a1"), DisplayName = "Household", FullName = "Household", NodeType = NodeType.Household },
                    new NodeDto { NodeId = CurrencyAssets.PlayMoneyId, DisplayName = "PMD", FullName = "Play Money Dollar", NodeType = NodeType.Asset }),
                Symbol = Rows(new SymbolDto { Scheme = SymbolScheme.Currency, Code = "PMD", Currency = "PMD", NodeId = CurrencyAssets.PlayMoneyId }),
            };
        }

        var close = DateTimeOffset.Parse("2026-11-13T21:35:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var (account, aapl, msft, dollar, broker, model) = (Guid.Parse(Account), Guid.Parse(Aapl), Guid.Parse(Msft), Guid.Parse(Dollar), Guid.Parse(Broker), Guid.Parse(Model));

        // The household holds the Joe 10 portfolio, whose model governs the account in it.
        var (household, portfolio) = (Guid.Parse("4a6f6531-3020-7061-7065-7200000000a1"), Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2"));
        return new LedgerSyncChanges
        {
            CurrencyRate = Rows(new CurrencyRateDto { FromCurrency = "USD", ToCurrency = "USD", Rate = 1m }),
            Institution = Rows(new InstitutionDto { InstitutionId = broker, Name = "Play Money Brokerage", Source = EventSource.Simulator, SettlementAssetId = dollar }),
            Model = Rows(new ModelDto { ModelId = model, Name = "Joe 10", Band = 0.05m }),
            Node = Rows(
                new NodeDto { NodeId = household, DisplayName = "Household", FullName = "Household", NodeType = NodeType.Household },
                new NodeDto { NodeId = portfolio, DisplayName = "Joe 10", FullName = "Joe 10", NodeType = NodeType.Portfolio },
                new NodeDto { NodeId = account, DisplayName = "Play Money", FullName = "Joe 10's Play Money account", NodeType = NodeType.Account },
                new NodeDto { NodeId = aapl, DisplayName = "Apple", FullName = "Apple Inc.", NodeType = NodeType.Asset },
                new NodeDto { NodeId = msft, DisplayName = "Microsoft", FullName = "Microsoft Corporation", NodeType = NodeType.Asset },
                new NodeDto { NodeId = dollar, DisplayName = "USD", FullName = "US Dollar", NodeType = NodeType.Asset },
                new NodeDto { NodeId = CurrencyAssets.PlayMoneyId, DisplayName = "PMD", FullName = "Play Money Dollar", NodeType = NodeType.Asset }),
            Account = Rows(new AccountDto { AccountId = account, AccountType = AccountType.Brokerage, ExternalAccountId = "PAPER-100010", InstitutionId = broker }),
            Portfolio = Rows(new PortfolioDto { PortfolioId = portfolio, ModelId = model }),
            Edge = Rows(
                new EdgeDto { ChildNodeId = portfolio, ParentNodeId = household, Position = 0, Since = new DateOnly(2026, 10, 15) },
                new EdgeDto { ChildNodeId = account, ParentNodeId = portfolio, Position = 0, Since = new DateOnly(2026, 10, 15) }),
            AccountDay = Rows(
                new AccountDayDto { AccountId = account, Currency = "USD", Date = new DateOnly(2026, 10, 15), Value = 999_978.82m, Flow = 1_000_000m },
                new AccountDayDto { AccountId = account, Currency = "USD", Date = new DateOnly(2026, 10, 16), Value = 990_730.22m, Flow = 0m, Return = -0.0092m },
                new AccountDayDto { AccountId = account, Currency = "USD", Date = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, Flow = 0m, Return = -0.0045m }),
            AccountFlow = Rows(new AccountFlowDto { AccountId = account, NetContributions = 1_000_000m, Currency = "USD" }),
            Favorite = Rows<FavoriteDto>(this.IsStarred ? [new FavoriteDto { UserId = Guid.Parse(MyUserId), NodeId = portfolio, Position = 0 }, new FavoriteDto { UserId = Guid.NewGuid(), NodeId = portfolio, Position = 0 }] : [new FavoriteDto { UserId = Guid.NewGuid(), NodeId = portfolio, Position = 0 }]),
            Restriction = Rows(new RestrictionDto { PortfolioId = portfolio, Scheme = "Ticker", Code = "META" }),
            PortfolioDay = Rows(
                new PortfolioDayDto { PortfolioId = portfolio, Currency = "USD", Date = new DateOnly(2026, 10, 15), Value = 999_978.82m, Flow = 1_000_000m },
                new PortfolioDayDto { PortfolioId = portfolio, Currency = "USD", Date = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, Flow = 0m, Return = -0.0045m }),
            PortfolioStatistic = this.IsPortfolioMeasured ? Rows(new PortfolioStatisticDto { PortfolioId = portfolio, Currency = "USD", From = new DateOnly(2026, 10, 15), Through = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, NetFlows = 1_000_000m, Returns = 21, TotalReturn = 0.048568m, AnnualizedReturn = 0.766676m, Volatility = 0.255758m, SharpeRatio = 2.187468m, MaximumDrawdown = 0.04146m, IsRanked = true, }) : Rows(new PortfolioStatisticDto { PortfolioId = portfolio, Currency = "USD", NetFlows = 0m }),   // as the ledger writes it before its first measured close
            AccountStatistic = Rows(new AccountStatisticDto
            {
                AccountId = account,
                Currency = "USD",
                From = new DateOnly(2026, 10, 15),
                Through = new DateOnly(2026, 11, 13),
                Value = 1_048_545.32m,
                NetFlows = 1_000_000m,
                Returns = 21,
                TotalReturn = 0.048568m,
                AnnualizedReturn = 0.766676m,
                Volatility = 0.255758m,
                SharpeRatio = 2.187468m,
                MaximumDrawdown = 0.04146m,
                IsRanked = true,
            }),
            Asset = Rows(
                new AssetDto { AssetId = aapl, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" },
                new AssetDto { AssetId = msft, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" },
                new AssetDto { AssetId = dollar, AssetType = AssetType.Cash, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" },
                new AssetDto { AssetId = CurrencyAssets.PlayMoneyId, AssetType = AssetType.Cash, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "PMD" }),
            EffectivePrice = Rows(
                new EffectivePriceDto { AssetId = aapl, Price = 342.10m, Currency = "USD", AsOf = close, Source = PriceSource.Market },
                new EffectivePriceDto { AssetId = msft, Price = 510.00m, Currency = "USD", AsOf = close, Source = PriceSource.Market },
                new EffectivePriceDto { AssetId = dollar, Price = 1m, Currency = "USD", AsOf = close.AddDays(-30), Source = PriceSource.Market }),
            Position = Rows(
                Holding(account, aapl, AssetType.Equity, 1052m),
                Holding(account, msft, AssetType.Equity, 1100m),
                Holding(account, dollar, AssetType.Cash, 127_656.12m)),
            Symbol = Rows(
                new SymbolDto { Scheme = "Ticker", Code = "AAPL", Currency = "USD", NodeId = aapl },
                new SymbolDto { Scheme = "Ticker", Code = "MSFT", Currency = "USD", NodeId = msft },
                new SymbolDto { Scheme = "Currency", Code = "USD", Currency = "USD", NodeId = dollar },
                new SymbolDto { Scheme = "Currency", Code = "PMD", Currency = "PMD", NodeId = CurrencyAssets.PlayMoneyId }),
            Weight = Rows(
                new WeightDto { ModelId = model, AssetId = aapl, Fraction = 0.36m },
                new WeightDto { ModelId = model, AssetId = msft, Fraction = 0.54m }),
        };
    }
}
