using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Ledger;

namespace TangentAtlas.Web.Tests;

/// <summary>The site connected to a ledger: sign-in returns a code; the signed-in page reads the ledger as the person.</summary>
public class LedgerSiteFactory : ConfiguredSiteFactory
{
    public const string Scope = "api://99999999-8888-7777-6666-555555555555/Ledger.Read api://99999999-8888-7777-6666-555555555555/Ledger.Write";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Ledger:Server", "http://ledger.test/");
        builder.UseSetting("Ledger:Scope", Scope);
        builder.UseSetting("Ledger:CertificateThumbprint", "0000000000000000000000000000000000000000");
        base.ConfigureWebHost(builder);
    }
}

/// <summary>
/// The ledger-connected site with a credential it can load: a throwaway certificate, put in the current user's store for
/// the test and taken out after it.
/// </summary>
public class CredentialedLedgerSiteFactory : ConfiguredSiteFactory
{
    private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 certificate;

    public CredentialedLedgerSiteFactory()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=Tangent Atlas Website (test)", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null, System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.PersistKeySet);
        using var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
        store.Add(certificate);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Ledger:Server", "http://ledger.test/");
        builder.UseSetting("Ledger:Scope", LedgerSiteFactory.Scope);
        builder.UseSetting("Ledger:CertificateThumbprint", certificate.Thumbprint);
        base.ConfigureWebHost(builder);
    }

    public override async ValueTask DisposeAsync()
    {
        using (var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser))
        {
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
            store.Remove(certificate);
        }

        certificate.Dispose();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

/// <summary>A person signed in to the ledger-connected site; the ledger and the identity provider are stand-ins.</summary>
public class SignedInLedgerSiteFactory : LedgerSiteFactory
{
    public StandInLedger Ledger { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // Each request starts the person's live ledger afresh, so a test sees the stand-in as that test set it.
        builder.UseSetting("Ledger:KeepAlive", "00:00:00");
        builder.UseSetting("Ledger:TenantRefresh", "00:00:00.200");
        builder.ConfigureServices(services =>
        {
            SignedInSiteFactory.SignIn(services);
            services.AddSingleton<ITokenAcquisition>(new StandInTokens());
            services.AddHttpClient(LiveLedgers.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Ledger);
        });
    }

    /// <summary>Hands out a fixed token; the stand-in ledger checks it.</summary>
    private sealed class StandInTokens : ITokenAcquisition
    {
        public Task<string> GetAccessTokenForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            Task.FromResult(scopes.SequenceEqual(Scope.Split(' ')) && authenticationScheme == "OpenIdConnect" ? "the-persons-token" : "wrong-scope-or-scheme");

        public Task<Microsoft.Identity.Client.AuthenticationResult> GetAuthenticationResultForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public Task<string> GetAccessTokenForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public Task<Microsoft.Identity.Client.AuthenticationResult> GetAuthenticationResultForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public void ReplyForbiddenWithWwwAuthenticateHeader(IEnumerable<string> scopes, Microsoft.Identity.Client.MsalUiRequiredException msalServiceException, string? authenticationScheme, HttpResponse? httpResponse = null) =>
            throw new NotSupportedException();

        public string GetEffectiveAuthenticationScheme(string? authenticationScheme) => authenticationScheme ?? "OpenIdConnect";

        public Task ReplyForbiddenWithWwwAuthenticateHeaderAsync(IEnumerable<string> scopes, Microsoft.Identity.Client.MsalUiRequiredException msalServiceException, HttpResponse? httpResponse = null) =>
            throw new NotSupportedException();
    }
}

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
    private const string Msft = "b392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    private const string Dollar = "c392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    public const string Broker = "d392f7e0-339b-83d7-b1ff-bf8b60012fb7";
    private const string Model = "e392f7e0-339b-83d7-b1ff-bf8b60012fb7";

    public const string OtherTenant = "0f0f0f0f-0000-0000-0000-00000000000a";

    public const string OtherAccount = "0f0f0f0f-0000-0000-0000-00000000000b";

    public static readonly Guid Epoch = Guid.Parse("00000000-0000-0000-0000-0000000e0c40");

    public static readonly JsonSerializerOptions Json = CreateJson();

    private readonly Lock gate = new();
    private readonly List<(long Sequence, Guid TenantId, LedgerSyncChanges Changes)> published = [];
    private TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long sequence = 100;

    public bool IsMember { get; set; } = true;

    /// <summary>The Joe 10's tenant no longer admits the person: its feed answers 404 (as the ledger does to a non-member).</summary>
    public bool IsRevoked { get; set; }

    /// <summary>The person also belongs to another tenant, listed first (as the walkthrough's sample firm is in production).</summary>
    public bool AlsoInAnotherTenant { get; set; }

    /// <summary>What the person's tenant list fails with, if anything: a timeout, as after the page was left idle.</summary>
    public Exception? TenantsFailWith { get; set; }

    public List<string> Requests { get; } = [];

    /// <summary>How many times the market history was asked for.</summary>
    public int MarketRequests { get; set; }

    /// <summary>What the website wrote, in order: each POST's path and body.</summary>
    public List<(string Path, string Body)> Writes { get; } = [];

    /// <summary>The person's user key in the Joe 10's tenant.</summary>
    public const string MyUserId = "5a000000-0000-0000-0000-0000000000a1";

    /// <summary>Whether the person has starred the Joe 10 portfolio.</summary>
    public bool IsStarred { get; set; } = true;

    /// <summary>Whether the ledger has measured the Joe 10 portfolio yet (its statistics exist after its first close).</summary>
    public bool IsPortfolioMeasured { get; set; } = true;

    /// <summary>Wakes the waiting long polls, as a commit would (they answer with whatever is now true).</summary>
    public void Wake()
    {
        TaskCompletionSource answered;
        lock (gate)
        {
            answered = next;
            next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        answered.TrySetResult();
    }

    /// <summary>Commits a change to a tenant: the next sync after it brings it, and a waiting long poll answers.</summary>
    public void Publish(Guid tenantId, LedgerSyncChanges changes)
    {
        TaskCompletionSource answered;
        lock (gate)
        {
            published.Add((++sequence, tenantId, changes));
            answered = next;
            next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        answered.TrySetResult();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        lock (Requests)
        {
            Requests.Add(path);
        }

        if (request.Headers.Authorization?.ToString() != "Bearer the-persons-token")
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (request.Method == HttpMethod.Post)
        {
            return await WriteAsync(request, cancellationToken);
        }

        if (request.RequestUri.AbsolutePath == "/v1/me/tenants")
        {
            if (TenantsFailWith is { } failure)
            {
                throw failure;
            }

            return Ok(!IsMember ? "[]" : AlsoInAnotherTenant ? $"[\"{OtherTenant}\",\"{Tenant}\"]" : $"[\"{Tenant}\"]");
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
            var codes = (parameters["codes"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            var q = (parameters["q"] ?? "").Trim();
            var found = codes.Length > 0
                ? listed.Where(security => codes.Contains(security.code, StringComparer.OrdinalIgnoreCase))
                : listed.Where(security => q.Length > 0 && (security.code.StartsWith(q, StringComparison.OrdinalIgnoreCase) || security.name.Contains(q, StringComparison.OrdinalIgnoreCase)));
            return Ok(JsonSerializer.Serialize(found.ToArray(), Json));
        }

        // Market history: five years and a quarter of weekday closes for any ticker but NOPE, and the risk-free rate.
        var market = System.Text.RegularExpressions.Regex.Match(request.RequestUri.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/market/history$");
        if (market.Success)
        {
            lock (Requests)
            {
                MarketRequests++;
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
        if (IsRevoked && tenantId == Guid.Parse(Tenant))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var since = long.Parse(query["since"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        if (since == 0 || query["epoch"] != Epoch.ToString())
        {
            return Ok(JsonSerializer.Serialize(new LedgerSyncResponse { Epoch = Epoch, Through = sequence, Reset = true, Tables = Only(Snapshot(tenantId), query["tables"]) }, Json));
        }

        var waitUntil = DateTimeOffset.UtcNow.AddSeconds(int.Parse(query["wait"] ?? "0", System.Globalization.CultureInfo.InvariantCulture));
        while (true)
        {
            Task changed;
            if (IsRevoked && tenantId == Guid.Parse(Tenant))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            lock (gate)
            {
                // The changes go out in order, one commit per answer, as the ledger's would: answering with only the latest
                // would skip an earlier commit when two land between polls (a new portfolio's rows, then its deposit), and the
                // replica would get the deposit's flow for an account it never received.
                var first = published.FirstOrDefault(item => item.Sequence > since && item.TenantId == tenantId);
                if (first.Changes is not null || DateTimeOffset.UtcNow >= waitUntil)
                {
                    return Ok(JsonSerializer.Serialize(new LedgerSyncResponse { Epoch = Epoch, Through = first.Changes is null ? sequence : first.Sequence, Tables = Only(first.Changes ?? new(), query["tables"]) }, Json));
                }

                changed = next.Task;
            }

            await Task.WhenAny(changed, Task.Delay(waitUntil - DateTimeOffset.UtcNow, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Takes a write as the ledger would from a member with Ledger.Write: a batch of inserted rows (the tree's and the
    /// model's tables come back by the sync), or a transaction (a deposit: its account's net contributions come back).
    /// </summary>
    private async Task<HttpResponseMessage> WriteAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        lock (Writes)
        {
            Writes.Add((request.RequestUri!.AbsolutePath, body));
        }

        var match = System.Text.RegularExpressions.Regex.Match(request.RequestUri!.AbsolutePath, "^/v1/tenants/([0-9a-f-]{36})/(batch|events)$");
        if (!match.Success || match.Groups[1].Value != Tenant)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var tenantId = Guid.Parse(Tenant);
        using var document = JsonDocument.Parse(body);
        if (match.Groups[2].Value == "events")
        {
            // A deposit or a balance comes back as its account's net contributions in the deposit's currency (dollars for the
            // household's dollar, Play Money for any other: the site creates only Play Money); other events (transfers of
            // securities) are taken without changing what the person sees.
            var transaction = JsonSerializer.Deserialize<TransactionMessage>(body, EventMessages.Options)!;
            if (transaction.Events.FirstOrDefault(message => message.EventType == EventType.CashMovement) is { } message)
            {
                var deposit = JsonSerializer.Deserialize<CashMovementEvent>(message.Payload.GetRawText(), Json)!;
                var currency = deposit.Items.All(item => item.AssetId == Guid.Parse(Dollar)) ? "USD" : "PMD";
                Publish(tenantId, new LedgerSyncChanges { AccountFlow = Rows(new AccountFlowDto { AccountId = deposit.AccountId, Currency = currency, NetContributions = deposit.Items.Sum(item => item.Amount ?? 0m) }) });
            }

            return Ok(JsonSerializer.Serialize(new TransactionResult(transaction.TransactionId, TransactionStatus.Committed, sequence, []), EventMessages.Options));
        }

        T[] Of<T>(string table) => [.. document.RootElement.GetProperty("operations").EnumerateArray()
            .Where(operation => operation.GetProperty("table").GetString() == table && operation.GetProperty("action").GetString() != "Delete")
            .Select(operation => operation.GetProperty("row").Deserialize<T>(Json)!)];

        // A delete names its row by key (the site deletes favorites, restrictions and a chart's members): it comes back as the
        // row deleted.
        T[] Deleted<T>(string table) => [.. document.RootElement.GetProperty("operations").EnumerateArray()
            .Where(operation => operation.GetProperty("table").GetString() == table && operation.GetProperty("action").GetString() == "Delete")
            .Select(operation => operation.GetProperty("key").Deserialize<T>(Json)!)];
        var unstarred = Deleted<FavoriteDto>("Favorite");
        Publish(tenantId, new LedgerSyncChanges
        {
            Node = Rows(Of<NodeDto>("Node")),
            Model = Rows(Of<ModelDto>("Model")),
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
        });
        return Ok("[]");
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

        var close = DateTimeOffset.Parse("2026-11-13T21:35:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var (account, aapl, msft, dollar, broker, model) = (Guid.Parse(Account), Guid.Parse(Aapl), Guid.Parse(Msft), Guid.Parse(Dollar), Guid.Parse(Broker), Guid.Parse(Model));

        // The household holds the Joe 10 portfolio, whose model governs the account in it.
        var (household, portfolio) = (Guid.Parse("4a6f6531-3020-7061-7065-7200000000a1"), Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2"));
        return new LedgerSyncChanges
        {
            CurrencyRate = Rows(new CurrencyRateDto { FromCurrency = "USD", ToCurrency = "USD", Rate = 1m }),
            Institution = Rows(new InstitutionDto { InstitutionId = broker, Name = "Play Money Brokerage", Source = EventSource.Simulator }),
            Model = Rows(new ModelDto { ModelId = model, Name = "Joe 10", Band = 0.05m }),
            Node = Rows(
                new NodeDto { NodeId = household, DisplayName = "Household", FullName = "Household", NodeType = NodeType.Household },
                new NodeDto { NodeId = portfolio, DisplayName = "Joe 10", FullName = "Joe 10", NodeType = NodeType.Portfolio },
                new NodeDto { NodeId = account, DisplayName = "Play Money", FullName = "Joe 10's Play Money account", NodeType = NodeType.Account },
                new NodeDto { NodeId = aapl, DisplayName = "Apple", FullName = "Apple Inc.", NodeType = NodeType.Asset },
                new NodeDto { NodeId = msft, DisplayName = "Microsoft", FullName = "Microsoft Corporation", NodeType = NodeType.Asset },
                new NodeDto { NodeId = dollar, DisplayName = "USD", FullName = "US Dollar", NodeType = NodeType.Asset }),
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
            Favorite = Rows<FavoriteDto>(IsStarred ? [new FavoriteDto { UserId = Guid.Parse(MyUserId), NodeId = portfolio, Position = 0 }, new FavoriteDto { UserId = Guid.NewGuid(), NodeId = portfolio, Position = 0 }] : [new FavoriteDto { UserId = Guid.NewGuid(), NodeId = portfolio, Position = 0 }]),
            Restriction = Rows(new RestrictionDto { PortfolioId = portfolio, Scheme = "Ticker", Code = "META" }),
            PortfolioDay = Rows(
                new PortfolioDayDto { PortfolioId = portfolio, Currency = "USD", Date = new DateOnly(2026, 10, 15), Value = 999_978.82m, Flow = 1_000_000m },
                new PortfolioDayDto { PortfolioId = portfolio, Currency = "USD", Date = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, Flow = 0m, Return = -0.0045m }),
            PortfolioStatistic = IsPortfolioMeasured ? Rows(new PortfolioStatisticDto
            {
                PortfolioId = portfolio, Currency = "USD", From = new DateOnly(2026, 10, 15), Through = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, NetFlows = 1_000_000m, Returns = 21,
                TotalReturn = 0.048568m, AnnualizedReturn = 0.766676m, Volatility = 0.255758m, SharpeRatio = 2.187468m, MaximumDrawdown = 0.04146m, IsRanked = true,
            }) : Rows(new PortfolioStatisticDto { PortfolioId = portfolio, Currency = "USD", NetFlows = 0m }),   // as the ledger writes it before its first measured close
            AccountStatistic = Rows(new AccountStatisticDto
            {
                AccountId = account, Currency = "USD", From = new DateOnly(2026, 10, 15), Through = new DateOnly(2026, 11, 13), Value = 1_048_545.32m, NetFlows = 1_000_000m, Returns = 21,
                TotalReturn = 0.048568m, AnnualizedReturn = 0.766676m, Volatility = 0.255758m, SharpeRatio = 2.187468m, MaximumDrawdown = 0.04146m, IsRanked = true,
            }),
            Asset = Rows(
                new AssetDto { AssetId = aapl, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" },
                new AssetDto { AssetId = msft, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" },
                new AssetDto { AssetId = dollar, AssetType = AssetType.Cash, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "USD" }),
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
                new SymbolDto { Scheme = "Currency", Code = "USD", Currency = "USD", NodeId = dollar }),
            Weight = Rows(
                new WeightDto { ModelId = model, AssetId = aapl, Fraction = 0.36m },
                new WeightDto { ModelId = model, AssetId = msft, Fraction = 0.54m }),
        };
    }

    public static PositionDto Holding(Guid account, Guid asset, AssetType type, decimal quantity, string currency = "USD") => new()
    {
        AccountId = account, AssetId = asset, AssetType = type, Quantity = quantity, QuantityFactor = 1m, PriceFactor = 1m,
        QuoteCurrency = currency, LastEffectiveTime = DateTimeOffset.Parse("2026-11-13T21:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
    };
}

public class LedgerSignInTests(LedgerSiteFactory factory) : IClassFixture<LedgerSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task SignInAsksForACodeAndThePersonsLedgerPermissions()
    {
        var response = await client.GetAsync("/account/signin", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Uri.UnescapeDataString(response.Headers.Location!.ToString());
        Assert.StartsWith(ConfiguredSiteFactory.AuthorizationEndpoint, location);
        Assert.Contains($"client_id={ConfiguredSiteFactory.ClientId}", location);
        Assert.Contains("response_type=code", location);
        Assert.Contains("offline_access", location);
        Assert.Contains("email", location);
        Assert.All(LedgerSiteFactory.Scope.Split(' '), scope => Assert.Contains(scope, location));   // to read and to write
        Assert.Contains("code_challenge=", location);   // PKCE
    }

    /// <summary>
    /// The ID token's claims keep Entra's names (oid, name, email): Microsoft.Identity.Web brings a token handler of its
    /// own, which would otherwise rename oid, and sign-in would fail for want of it (found signing in, November 15).
    /// </summary>
    [Fact]
    public async Task TheIdTokensClaimsKeepEntrasNames()
    {
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>>()
            .Get(Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectDefaults.AuthenticationScheme);
        var token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(
            """{"oid":"00000000-0000-0000-0000-0000000000aa","name":"Pat","email":"pat@example.com"}""");
        var parameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            SignatureValidator = (text, _) => new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(text),
        };

        var result = await options.TokenHandler.ValidateTokenAsync(token, parameters);

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal("00000000-0000-0000-0000-0000000000aa", result.ClaimsIdentity.FindFirst("oid")?.Value);
        Assert.Equal("pat@example.com", result.ClaimsIdentity.FindFirst("email")?.Value);
    }

    [Fact]
    public async Task SignUpStillOpensTheUserFlowOnItsSignUpPage()
    {
        var response = await client.GetAsync("/account/signup?understood=yes", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("prompt=create", response.Headers.Location!.ToString());
    }
}

public class LedgerAccountsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task TheDashboardShowsMembersAndACardForEachStarredPortfolio()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

        // Members: the household's top level (the household itself is never shown), each row its kind, name and value, and
        // its star; the name opens its page.
        Assert.Matches(@"ta-members[\s\S]*?<h2 id=""members-heading"" class=""ta-card-title"">Members</h2>", html);
        Assert.Matches(@"href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"">\s*<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Portfolio""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"" title=""Joe 10"">Joe 10</span>\s*<span class=""ta-member-value"">\$1,048,545\.32</span>", html);
        Assert.Matches(@"class=""ta-member-star"" aria-pressed=""true""\s+aria-label=""Unstar Joe 10""", html);
        Assert.DoesNotContain(">Household<", html);

        // "+ New" asks for a portfolio or an account (New account then asks where it is); each row has its trash can, a
        // portfolio's only when it is empty.
        // "+ New": the short names with their icons, no descriptions (founder, November 28).
        Assert.Matches(@"href=""portfolios/new""><svg class=""ta-icon ""[\s\S]*?</svg>Portfolio</a>", html);
        Assert.Matches(@"href=""accounts/new""><svg class=""ta-icon ""[\s\S]*?</svg>Account</a>", html);
        Assert.Matches(@"href=""charts/new""><svg class=""ta-icon ""[\s\S]*?</svg>Chart</a>", html);
        Assert.DoesNotContain("Updated ", html);   // no "Updated …" line under Members
        Assert.Matches(@"<span class=""ta-member-tools""><button type=""button"" class=""ta-member-star""[^>]*aria-label=""Unstar Joe 10""[\s\S]*?<summary class=""ta-item-menu-button"" aria-label=""Actions for Joe 10""", html);   // the star, then the ⋯ menu

        // The card of the starred portfolio (the person's own favorite; another user's is not theirs), in Ken's layout, its
        // bar by asset class in whole percent.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "ta-portfolio-card\""));
        Assert.Contains("aria-label=\"Joe 10: Stocks 88%, Cash 12%\"", html);
        Assert.DoesNotContain("Since October 15, 2026", html);   // no "since" line (founder, November 27)
        Assert.Contains("class=\"ta-holdings-name ta-card-link\" href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // the whole card opens it
        Assert.Matches(@"Return</span><span class=""ta-plan-value"">4\.9%", html);   // under a year: not annualized
        Assert.Matches(@"Sharpe ratio</span><span class=""ta-plan-value"">2\.19", html);
        Assert.Matches(@"Worst drop</span><span class=""ta-plan-value"">−4\.1%", html);
        Assert.Matches(@"\$1,000,000 grew to</span><span class=""ta-plan-value"">\$1,049k", html);

        // Gone for now: the status bar, the greeting, the accounts grouped by type, the tree.
        Assert.DoesNotContain("ta-status-bar", html);
        Assert.DoesNotContain("Hello,", html);
        Assert.DoesNotContain("Linking: coming soon", html);
        Assert.DoesNotContain("ta-tree-portfolio", html);
    }

    [Fact]
    public async Task ThePortfolioPageIsTheWorkspace()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2", TestContext.Current.CancellationToken));

        Assert.Contains("<ol><li><a href=\"dashboard\">Dashboard</a></li><li aria-current=\"page\">Joe 10</li></ol>", html);   // the trail, no value

        // Members, as on the dashboard: its account, opening the account's page, valued to the dollar, with its star (founder,
        // November 28: any member can be starred); "+ New" offers a chart too.
        Assert.Matches(@"href=""accounts/" + StandInLedger.Account + @""" title=""Play Money Brokerage"">\s*<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Play Money ••0010</span>\s*<span class=""ta-member-value"">\$1,048,545</span>", html);
        Assert.Contains("aria-label=\"Star Play Money ••0010\"", html);
        Assert.Contains("href=\"portfolios/new?parent=4a6f6531-3020-7061-7065-7200000000a2\"", html);
        Assert.Contains("href=\"charts/new?parent=4a6f6531-3020-7061-7065-7200000000a2\"", html);
        Assert.Contains($"href=\"accounts/new?portfolio=4a6f6531-3020-7061-7065-7200000000a2\"", html);

        // Managed as: its model, its cash rule and its restricted list; Commit Changes, disabled until something changes.
        Assert.Matches(@"<option selected="""">Fixed percents</option>|<option selected>Fixed percents</option>", html);
        Assert.Contains("<dt>Model</dt><dd>Joe 10</dd>", html);
        Assert.Contains("<dt>Restricted list</dt><dd><span>META</span></dd>", html);

        // META, restricted and not held: a dead tile in Stocks (worth nothing, so last by value); its ⋯ menu offers only
        // Unrestrict (founder, November 28: Restrict and Unrestrict, one or the other; no removing, no dragging).
        Assert.Matches(@"class=""ta-holding-tile ta-line-restricted""[^>]*>[\s\S]*?ta-holding-symbol"">META</div>\s*<div class=""ta-holding-shares"">Restricted</div>", html);
        Assert.Matches(@"Actions for META[\s\S]*?</svg>Unrestrict</button>\s*</div>", html);
        Assert.Contains("<summary class=\"ta-item-menu-button\" aria-label=\"Actions for MSFT\"", html);
        Assert.DoesNotContain("Show restricted", html);   // always shown, in the order chosen
        Assert.Matches(@"class=""ta-btn ta-btn-primary ta-commit"" disabled", html);

        // The search, then a tile for each asset class, cash first, each with its own view and sort.
        Assert.Contains("id=\"security-search\"", html);
        Assert.Matches(@"aria-label=""Cash""[\s\S]*aria-label=""Stocks""", html);
        Assert.Contains("aria-label=\"Stocks view\"", html);
        Assert.Contains("aria-label=\"Sort Stocks\"", html);
        Assert.Matches(@"ta-holding-symbol"">MSFT</div>\s*<div class=""ta-holding-shares"">54%</div>", html);   // by value: MSFT first
        Assert.Matches(@"Actions for MSFT[\s\S]*?</svg>Restrict</button>\s*</div>", html);   // Restrict only
        Assert.DoesNotContain(">Remove</button>", html);
        Assert.DoesNotContain("draggable=\"true\"", html);
        Assert.DoesNotContain("Actions for USD", html);                             // cash is the remainder: it stays

        // First, its card: its name, its value to the penny and its figures; no bar and no history (the tiles give its holdings).
        Assert.Matches(@"ta-portfolio-card-worth"">\$1,048,545\.32</span>[\s\S]*Sharpe ratio[\s\S]*id=""security-search""", html);
        Assert.DoesNotContain("<polyline", html);
        Assert.DoesNotContain("aria-label=\"Joe 10: Stocks 88%, Cash 12%\"", html);

        var other = WebUtility.HtmlDecode(await client.GetStringAsync($"/portfolios/{Guid.NewGuid()}", TestContext.Current.CancellationToken));
        Assert.Contains("Not one of your portfolios", other);
    }

    [Fact]
    public async Task APersonInTwoTenantsSeesTheAccountsOfBoth()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.AlsoInAnotherTenant = true;
        try
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

            // The other tenant's account is in no portfolio: a member at the top level.
            Assert.Matches(@"<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Smith Trust</span>", html);
            Assert.Contains($"href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // the Joe 10, in the second tenant
            Assert.Contains("$1,048,545.32", html);
        }
        finally
        {
            factory.Ledger.AlsoInAnotherTenant = false;
        }
    }

    [Fact]
    public async Task InvestmentsListsTheBrokerageAccount()
    {
        factory.Ledger.IsMember = true;
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/investments", TestContext.Current.CancellationToken));

        Assert.Contains($"href=\"accounts/{StandInLedger.Account}\"", html);
        Assert.Contains("Play Money Brokerage · ••0010", html);
        Assert.Contains("$1,048,545", html);
        Assert.Contains("4.86%", html);
    }

    [Fact]
    public async Task TheContentsShowAsTilesUntilThePersonChoosesDetails()
    {
        factory.Ledger.IsMember = true;
        var page = $"/accounts/{StandInLedger.Account}";

        var tiles = WebUtility.HtmlDecode(await client.GetStringAsync(page, TestContext.Current.CancellationToken));
        Assert.Contains("ta-tiles-grid", tiles);
        // A tile: ticker, shares, price, value, in that order; no weight bar.
        Assert.Matches(@"ta-holding-symbol"">AAPL</div>\s*<div class=""ta-holding-shares"">1,052 shares</div>\s*<div class=""ta-holding-price""><span>\$342\.10</span> per share</div>\s*<div class=""ta-holding-value"">\$359,889\.20</div>", tiles);
        // Cash is an asset like any other: its code, its quantity, its price of $1.00, its value.
        Assert.Matches(@"ta-holding-symbol"">USD</div>\s*<div class=""ta-holding-shares"">127,656 shares</div>\s*<div class=""ta-holding-price""><span>\$1\.00</span> per share</div>\s*<div class=""ta-holding-value"">\$127,656\.12</div>", tiles);
        Assert.DoesNotContain("ta-drift", tiles);

        var choose = await client.GetAsync(ContentsViews.Link(ContentsView.Details, page), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, choose.StatusCode);
        Assert.Equal(page, choose.Headers.Location!.OriginalString);
        var cookie = choose.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(ContentsViews.Cookie));

        using var request = new HttpRequestMessage(HttpMethod.Get, page);
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        var details = WebUtility.HtmlDecode(await (await client.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Contains("ta-details-name", details);
        Assert.DoesNotContain("ta-tiles-grid", details);
    }

    [Fact]
    public async Task ALivePageRemembersAViewWithoutLeaving()
    {
        // The live page changes the view in place and posts the choice; the next visit opens that way.
        var choose = await client.PostAsync("/contents-view/details", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, choose.StatusCode);
        var cookie = choose.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(ContentsViews.Cookie));
        Assert.StartsWith($"{ContentsViews.Cookie}=Details;", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);

        var unknown = await client.PostAsync("/contents-view/sideways", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.False(unknown.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TheViewChoicesWorkBeforeThePageIsLive()
    {
        // Prerendered, each choice is still a link that sets the view and comes back, for the moment before the page is live.
        factory.Ledger.IsMember = true;
        var page = $"/accounts/{StandInLedger.Account}";
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(page, TestContext.Current.CancellationToken));

        Assert.Contains($"href=\"{ContentsViews.Link(ContentsView.Details, page)}\"", html);
        Assert.Contains($"href=\"{ContentsViews.Link(ContentsView.Tiles, page)}\"", html);
    }

    [Fact]
    public async Task ChoosingAViewReturnsOnlyToThisSite()
    {
        var response = await client.GetAsync("/contents-view/details?returnUrl=" + Uri.EscapeDataString("//evil.example/"), TestContext.Current.CancellationToken);

        Assert.Equal("/dashboard", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task TheAccountsPageShowsItsHoldingsAndPerformance()
    {
        factory.Ledger.IsMember = true;
        var html = await client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken);

        Assert.Contains("Play Money", html);
        Assert.DoesNotContain("Paper money", html);                // the name and the number's last four identify it
        Assert.Contains("Invested by the Joe 10 model.", html);
        Assert.Matches(@"class=""ta-status-bar"" aria-label=""Score: Play Money""[\s\S]*?ta-score-value"">2\.19</div>", html);
        Assert.Contains("<polyline", html);        // the account's chart stays, last in its card
        Assert.Contains("$1,048,545", html);       // worth
        Assert.Contains("4.86%", html);            // total return
        Assert.Contains("25.58%", html);           // volatility
        Assert.Contains("2.19", html);             // Sharpe ratio
        Assert.Contains("worst drop 4.15%", html);
        Assert.Contains("AAPL", html);
        Assert.Contains("$359,889.20", html);
        Assert.Contains("USD", html);
        Assert.Contains("<polyline", html);        // the value at each close
        Assert.Contains("Updated November 13, 4:35 PM New York time.", html);
    }

    [Fact]
    public async Task SignedInPagesShowOnlyTheSignedInButtons()
    {
        var html = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Your net worth", html);
        Assert.DoesNotContain("When the storm hits", html);
        Assert.Contains("href=\"investments\"", html);   // in the menu
        Assert.Contains("Sign out", html);
    }

    [Fact]
    public async Task AnotherAccountIsNotShown()
    {
        factory.Ledger.IsMember = true;
        var html = await client.GetStringAsync($"/accounts/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Contains("Not one of your accounts", html);
        Assert.DoesNotContain("AAPL", html);
    }
}

/// <summary>
/// A person who has starred nothing.  A site of its own: the site keeps each person's live ledger between requests, so a
/// test that has already loaded a starred portfolio would show it here.
/// </summary>
public class NothingStarredTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    [Fact]
    public async Task TheDashboardSaysWhereStarredPortfoliosGo()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.IsStarred = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("ta-portfolio-card\"", html);
        Assert.Matches(@"class=""ta-member-star"" aria-pressed=""false""\s+aria-label=""Star Joe 10""", html);
        Assert.DoesNotContain("Star a member", html);   // an empty dashboard says enough (founder, November 28)
        Assert.Contains("href=\"portfolios/4a6f6531-3020-7061-7065-7200000000a2\"", html);   // still a member
    }
}

/// <summary>
/// A portfolio not measured yet.  A site of its own: a person's live ledger is kept between requests, so a test that
/// changes the stand-in's rows needs a site no other test has loaded.
/// </summary>
public class UnmeasuredPortfolioTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    /// <summary>
    /// Before the ledger has measured a portfolio (its first day), its card says what has been put in so far, from its
    /// accounts, not $0.
    /// </summary>
    [Fact]
    public async Task ACardBeforeItsFirstCloseSaysWhatWasPutIn()
    {
        factory.Ledger.IsMember = true;
        factory.Ledger.IsStarred = true;
        factory.Ledger.IsPortfolioMeasured = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/portfolios/4a6f6531-3020-7061-7065-7200000000a2", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("Not measured yet", html);                    // the figures' dashes say so
        Assert.DoesNotContain("<p class=\"ta-caption\">Since", html);
        Assert.Matches(@"\$1,000,000 grew to</span><span class=""ta-plan-value"">\$1,049k", html);
    }
}

/// <summary>
/// A person who belongs to no tenant.  A site of its own, for the same reason as <see cref="NothingStarredTests"/>.
/// </summary>
public class NoTenantTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    [Fact]
    public async Task APersonWithNoTenantSeesThePageAsBefore()
    {
        factory.Ledger.IsMember = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Paper money", html);
        Assert.Contains(">Members</h2>", html);
        Assert.DoesNotContain("Linking accounts", html);   // just Members and "+ New" (founder, November 28)
        Assert.DoesNotContain("Nothing here yet", html);
    }
}

public class LedgerTokenTests(CredentialedLedgerSiteFactory factory) : IClassFixture<CredentialedLedgerSiteFactory>
{
    /// <summary>
    /// The site's real token acquisition, for a person whose token it doesn't hold (as after a restart): it asks them to
    /// sign in again, rather than failing for want of its settings (found signing in, November 15: the default scheme is
    /// the cookie, which has none).
    /// </summary>
    [Fact]
    public async Task APersonWhoseTokenTheSiteLacksIsAskedToSignInAgain()
    {
        using var scope = factory.Services.CreateScope();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost", 7062);
        context.Request.Path = "/accounts";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", "00000000-0000-0000-0000-0000000000aa"), new Claim("tid", "d400d921-89c1-4c47-8d91-16c7c2ed76cb")],
            "Test"));
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var ledgers = scope.ServiceProvider.GetRequiredService<LiveLedgers>();

        var exception = await Record.ExceptionAsync(() => ledgers.AcquireAsync(context.User, TestContext.Current.CancellationToken));

        Assert.True(
            exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException,
            exception?.ToString());
    }
}

/// <summary>The signed-in pages follow the ledger: a Replica per person, kept current by the generated sync client.</summary>
public class LiveLedgerTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));

    [Fact]
    public async Task TheSignedInPagesRunInteractivelyAndThePublicPagesDoNot()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        foreach (var page in new[] { "/dashboard", "/investments", $"/accounts/{StandInLedger.Account}" })
        {
            var html = await client.GetStringAsync(page, TestContext.Current.CancellationToken);

            Assert.Contains("<!--Blazor:{\"type\":\"server\"", html);   // prerendered, then live over the circuit, frame and all
            Assert.Contains(page == "/dashboard" ? "Joe 10" : "Play Money", html);
        }

        foreach (var page in new[] { "/when-the-storm-hits", "/privacy", "/your-plan" })   // the landing page sends someone signed in to the dashboard
        {
            Assert.DoesNotContain("<!--Blazor:{\"type\":\"server\"", await client.GetStringAsync(page, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task AnAccountsTitleComesFromTheViewModel()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken));

        Assert.Contains("<title>Play Money · Tangent Atlas</title>", html);
        Assert.Matches(@"<nav class=""ta-breadcrumb"" aria-label=""Breadcrumb""><ol><li><a href=""dashboard"">Dashboard</a></li><li><a href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"">Joe 10</a></li><li aria-current=""page"">Play Money ••0010</li></ol><a class=""ta-breadcrumb-back"" href=""portfolios/4a6f6531-3020-7061-7065-7200000000a2"" aria-label=""Back to Joe 10"">‹ Joe 10</a>", html);
    }

    [Fact]
    public async Task AFailureStartingTheLedgerShowsTheNoticeAndTheNextLoadRecovers()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        factory.Ledger.TenantsFailWith = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 75 seconds elapsing.");
        try
        {
            var response = await client.GetAsync("/dashboard", TestContext.Current.CancellationToken);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("An error occurred while processing your request", html);
            Assert.Contains("Your accounts couldn&#x27;t be loaded just now. Reload the page to try again.", html);
        }
        finally
        {
            factory.Ledger.TenantsFailWith = null;
        }

        var again = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Contains("Joe 10", again);
        Assert.DoesNotContain("couldn&#x27;t be loaded", again);
    }

    [Fact]
    public async Task ThePagesAskOnlyForTheTablesTheyRead()
    {
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);

        string first;
        lock (factory.Ledger.Requests)
        {
            first = factory.Ledger.Requests.Last(path => path.Contains("/changes?since=0", StringComparison.Ordinal));
        }

        var tables = System.Web.HttpUtility.ParseQueryString(new Uri(new Uri("http://ledger.test"), first).Query)["tables"]!.Split(',');
        Assert.Contains("Position", tables);
        Assert.Contains("AccountStatistic", tables);
        Assert.Contains("Node", tables);          // a parent, added by the sync client
        Assert.DoesNotContain("Event", tables);
        Assert.DoesNotContain("Person", tables);
        Assert.DoesNotContain("Member", tables);
    }

    [Fact]
    public async Task APriceChangeReachesAnOpenPage()
    {
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
        Assert.NotNull(lease);
        Assert.Equal(359_889.20m, Aapl(lease!.View!).MarketValue);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lease.Changed += () => changed.TrySetResult();

        factory.Ledger.Publish(Guid.Parse(StandInLedger.Tenant), new LedgerSyncChanges
        {
            EffectivePrice = new LedgerSyncTable<EffectivePriceDto>
            {
                Rows = [new EffectivePriceDto { AssetId = Guid.Parse(StandInLedger.Aapl), Price = 350m, Currency = "USD", AsOf = DateTimeOffset.Parse("2026-11-16T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture), Source = PriceSource.Market }],
            },
        });

        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var account = lease.View!.Accounts.Single(item => item.AccountId == Guid.Parse(StandInLedger.Account));
        Assert.Equal(368_200m, Aapl(lease.View).MarketValue);              // 1,052 shares × $350
        Assert.Equal(1_056_856.12m, account.MarketValue);                   // the account follows
        Assert.Equal(56_856.12m, account.Gain);
        Assert.Equal(DateTimeOffset.Parse("2026-11-16T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture), lease.View.AsOf);
    }

    [Fact]
    public async Task APersonsPagesShareOneReplica()
    {
        var ledgers = factory.Services.GetRequiredService<LiveLedgers>();
        int Snapshots()
        {
            lock (factory.Ledger.Requests)
            {
                return factory.Ledger.Requests.Count(path => path.Contains("/changes?since=0", StringComparison.Ordinal));
            }
        }

        using var first = await ledgers.AcquireAsync(Person, TestContext.Current.CancellationToken);
        var before = Snapshots();
        using var second = await ledgers.AcquireAsync(Person, TestContext.Current.CancellationToken);

        Assert.Equal(before, Snapshots());
        Assert.Same(first!.View, second!.View);
    }

    [Fact]
    public async Task ATenantThePersonJoinsAppearsWithoutAReload()
    {
        factory.Ledger.IsMember = false;
        try
        {
            using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
            Assert.Null(lease!.View);   // the dashboard says linking accounts is the next step
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lease.Changed += () => changed.TrySetResult();

            factory.Ledger.IsMember = true;   // made a user of the Joe 10's tenant

            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(3, lease.View!.Accounts.Single(account => account.AccountId == Guid.Parse(StandInLedger.Account)).Holdings.Count);
            Assert.Null(lease.Problem);
        }
        finally
        {
            factory.Ledger.IsMember = true;
        }
    }

    [Fact]
    public async Task ATenantThePersonLeavesGoesWithoutAReload()
    {
        try
        {
            using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, TestContext.Current.CancellationToken);
            Assert.NotNull(lease!.View);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lease.Changed += () => changed.TrySetResult();

            factory.Ledger.IsRevoked = true;   // the tenant's feed refuses them before its list does
            factory.Ledger.Wake();

            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Null(lease.View);
            Assert.Null(lease.Problem);   // leaving a tenant isn't a failure
        }
        finally
        {
            factory.Ledger.IsRevoked = false;
        }
    }

    private static HoldingView Aapl(LedgerView view) =>
        view.Accounts.Single(account => account.AccountId == Guid.Parse(StandInLedger.Account)).Holdings.Single(holding => holding.Symbol == "AAPL");
}

public class LedgerTokenWithoutRequestTests(CredentialedLedgerSiteFactory factory) : IClassFixture<CredentialedLedgerSiteFactory>
{
    /// <summary>
    /// The live ledger asks for the person's token with no request in hand (it outlives the page that started it): the
    /// site's real token acquisition still answers, asking a person whose token it lacks to sign in again.
    /// </summary>
    [Fact]
    public async Task TheTokenIsAskedForWithoutARequest()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", "00000000-0000-0000-0000-0000000000ab"), new Claim("tid", "d400d921-89c1-4c47-8d91-16c7c2ed76cb")],
            "Test"));
        Assert.Null(factory.Services.GetRequiredService<IHttpContextAccessor>().HttpContext);

        var exception = await Record.ExceptionAsync(() => factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(user, TestContext.Current.CancellationToken));

        Assert.True(
            exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException,
            exception?.ToString());
    }
}
