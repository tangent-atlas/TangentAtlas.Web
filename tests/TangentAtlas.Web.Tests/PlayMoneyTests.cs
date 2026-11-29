using System.Security.Claims;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

namespace TangentAtlas.Web.Tests;

/// <summary>A new Play Money account's checks and the rows and balance it writes, against a household as the Replica has it.</summary>
public class NewAccountPlanTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid Joe10 = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();
    private static readonly Guid Broker = Guid.NewGuid();
    private static readonly DateTimeOffset Tuesday = new(2026, 11, 24, 21, 30, 0, TimeSpan.Zero);

    private static NewPortfolioContext Context() => new(
        Tenant,
        Household,
        [new PortfolioPlace(Household, "Top level", 0), new PortfolioPlace(Joe10, "Joe 10", 1)],
        new Dictionary<Guid, int> { [Household] = 2, [Joe10] = 3 },
        new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase) { ["USD"] = (Dollar, AssetType.Cash) },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PAPER-100010", "PAPER-100020" },
        Broker,
        Dollar,
        Guid.NewGuid(),
        2,
        []);

    private static NewAccountPlan Plan(NewAccountKind kind, decimal amount) =>
        new(Tenant, Joe10, kind, NewAccounts.Label(kind), "Kept for the house fund", amount);

    [Fact]
    public void ACheckingAccountIsReadOnlyLastInItsPortfolioWithItsBalanceEnteredByHand()
    {
        var write = NewAccounts.Build(Plan(NewAccountKind.Checking, 25_000m), Context(), Tuesday, Guid.NewGuid);
        var operations = write.Rows.Operations;

        Assert.Equal(["Node", "Account", "Symbol", "Edge"], operations.Select(operation => operation.Table));
        var node = Row<NodeDto>(operations, "Node");
        Assert.Equal(("Checking", "Kept for the house fund", NodeType.Account), (node.DisplayName, node.Description, node.NodeType));
        var account = Row<AccountDto>(operations, "Account");
        Assert.Equal((AccountType.Deposit, true, Broker, "PAPER-100030"), (account.AccountType, account.IsReadOnly, account.InstitutionId, account.ExternalAccountId));
        var edge = Row<EdgeDto>(operations, "Edge");
        Assert.Equal((Joe10, 3, new DateOnly(2026, 11, 24)), (edge.ParentNodeId, edge.Position, edge.Since));

        var balance = Payload<CashMovementEvent>(Assert.Single(write.Balance!.Events));
        Assert.Equal((CashMethod.Other, 25_000m, Dollar), (balance.Method, Assert.Single(balance.Items).Quantity, balance.Items[0].AssetId));
    }

    [Theory]
    [InlineData(NewAccountKind.CreditCard, AccountType.CreditCard)]
    [InlineData(NewAccountKind.Loan, AccountType.Loan)]
    public void WhatACardOrALoanOwesIsEnteredBelowZero(NewAccountKind kind, AccountType type)
    {
        var write = NewAccounts.Build(Plan(kind, 18_500m), Context(), Tuesday, Guid.NewGuid);

        Assert.Equal((type, true), (Row<AccountDto>(write.Rows.Operations, "Account").AccountType, Row<AccountDto>(write.Rows.Operations, "Account").IsReadOnly));
        Assert.Equal(-18_500m, Payload<CashMovementEvent>(write.Balance!.Events[0]).Items[0].Amount);
    }

    [Fact]
    public void ABrokerageAccountTradesAndStartsEmptyWithoutADeposit()
    {
        var write = NewAccounts.Build(Plan(NewAccountKind.Brokerage, 0m), Context(), Tuesday, Guid.NewGuid);

        Assert.Equal(["Node", "Account", "Brokerage", "Symbol", "Edge"], write.Rows.Operations.Select(operation => operation.Table));
        Assert.False(Row<AccountDto>(write.Rows.Operations, "Account").IsReadOnly);
        Assert.Null(write.Balance);
    }

    [Fact]
    public void AnAccountGoesInAPortfolioOrAtTheTopLevelWithANameOf32CharactersAndADescriptionOf255()
    {
        var problems = NewAccounts.Problems(Plan(NewAccountKind.Savings, -1m) with { PortfolioId = Guid.NewGuid(), Name = new string('n', 33), Description = new string('d', 256) }, Context());

        Assert.Contains("Choose the portfolio it goes in.", problems);
        Assert.Contains("Keep the name to 32 characters.", problems);
        Assert.Contains("Keep the description to 255 characters.", problems);
        Assert.Contains("Balance: from 0 to $100,000,000.", problems);
        Assert.Empty(NewAccounts.Problems(Plan(NewAccountKind.Savings, 1m) with { Name = new string('n', 32), Description = new string('d', 255) }, Context()));
        Assert.Empty(NewAccounts.Problems(Plan(NewAccountKind.Brokerage, 1m) with { PortfolioId = Household }, Context()));   // the top level (founder, November 27)
    }

    internal static T Payload<T>(EventMessage message) => message.Payload.Deserialize<T>(StandInLedger.Json)!;

    private static T Row<T>(IReadOnlyList<LedgerScriptOperation> operations, string table) =>
        operations.Where(operation => operation.Table == table).Select(operation => operation.Row!.Value.Deserialize<T>(StandInLedger.Json)!).First();
}

/// <summary>A Play Money account's holdings entered by hand: transfers of securities in and out, and cash moved.</summary>
public class HoldingEditTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Msft = Guid.NewGuid();
    private static readonly Guid Spy = Guid.NewGuid();
    private static readonly Guid Dollar = Guid.NewGuid();
    private static readonly DateTimeOffset Tuesday = new(2026, 11, 24, 21, 30, 0, TimeSpan.Zero);

    private static HoldingsEditContext Context(bool isPlayMoney = true, bool isReadOnly = false) => new(
        Tenant,
        Account,
        isPlayMoney,
        isReadOnly,
        isReadOnly ? [] : [new EditableHolding(Aapl, "AAPL", AssetType.Equity, 100m, 342.10m), new EditableHolding(Msft, "MSFT", AssetType.Equity, 50m, 510m)],
        isReadOnly ? -18_500m : 10_000m,
        new Dictionary<string, (Guid, AssetType)>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = (Aapl, AssetType.Equity), ["MSFT"] = (Msft, AssetType.Equity), ["SPY"] = (Spy, AssetType.Fund), ["PMD"] = (Dollar, AssetType.Cash) },
        Dollar,
        false,
        "PMD",
        new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["AAPL"] = Aapl, ["MSFT"] = Msft, ["SPY"] = Spy });

    [Fact]
    public void SharesComeInAndGoOutAsTransfersAndCashAsADeposit()
    {
        // AAPL up to 150, MSFT left out (removed), SPY (known) and QQQ (new) added, and $5,000 more cash.
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 150m), new HoldingTarget("spy", 10m), new HoldingTarget("QQQ", 20m, AssetType.Fund)], 15_000m);
        var write = HoldingEdits.Build(plan, Context(), Tuesday, Guid.NewGuid);

        Assert.Equal(["Node", "Asset", "Fund", "Symbol"], write.Rows.Operations.Select(operation => operation.Table));   // QQQ, new to the household
        Assert.Contains("\"currency\":\"PMD\"", write.Rows.Operations[3].Row!.Value.GetRawText(), StringComparison.Ordinal);   // listed in the account's currency
        var events = write.Changes!.Events;
        Assert.Equal([EventType.ReceiveAndDeliver, EventType.ReceiveAndDeliver, EventType.CashMovement], events.Select(message => message.EventType));
        Assert.All(events, message => Assert.Equal(EventSource.Simulator, message.Source));

        var incoming = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(events[0]);
        Assert.Equal(DeliveryReason.TransferIn, incoming.Reason);
        Assert.Equal([(Aapl, 50m, (decimal?)17_105m), (Spy, 10m, null)], incoming.Items.Take(2).Select(item => (item.AssetId, item.Quantity, item.Amount)));
        Assert.Equal(20m, incoming.Items[2].Quantity);   // QQQ, at no known price yet

        var outgoing = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(events[1]);
        Assert.Equal((DeliveryReason.TransferOut, Msft, -50m, (decimal?)-25_500m), (outgoing.Reason, outgoing.Items[0].AssetId, outgoing.Items[0].Quantity, outgoing.Items[0].Amount));

        var cash = NewAccountPlanTests.Payload<CashMovementEvent>(events[2]);
        Assert.Equal((Dollar, 5_000m, CashMethod.Ach), (cash.Items[0].AssetId, cash.Items[0].Quantity, cash.Method));
    }

    [Fact]
    public void NothingChangedWritesNothing()
    {
        var plan = new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", 100m), new HoldingTarget("MSFT", 50m)], 10_000m);
        var write = HoldingEdits.Build(plan, Context(), Tuesday, Guid.NewGuid);

        Assert.Empty(write.Rows.Operations);
        Assert.Null(write.Changes);
    }

    [Fact]
    public void AReadOnlyAccountsBalanceIsEnteredByHand()
    {
        var write = HoldingEdits.Build(new HoldingsEditPlan(Tenant, Account, [], -20_000m), Context(isReadOnly: true), Tuesday, Guid.NewGuid);

        var cash = NewAccountPlanTests.Payload<CashMovementEvent>(Assert.Single(write.Changes!.Events));
        Assert.Equal((-1_500m, CashMethod.Other), (cash.Items[0].Quantity, cash.Method));
    }

    [Fact]
    public void OnlyPlayMoneyIsEditedAndQuantitiesMakeSense()
    {
        Assert.Contains(
            "Only a Play Money account's holdings are entered by hand: the others come from their institution.",
            HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [], 0m), Context(isPlayMoney: false)));
        Assert.Contains("This account holds only cash: its balance.", HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("SPY", 1m)], 0m), Context(isReadOnly: true)));

        var problems = HoldingEdits.Problems(new HoldingsEditPlan(Tenant, Account, [new HoldingTarget("AAPL", -1m), new HoldingTarget("aapl", 2m), new HoldingTarget("PMD", 5m), new HoldingTarget("MSFT", 0.0000001m)], -1m), Context());
        Assert.Contains("AAPL: shares from 0 to 1,000,000,000.", problems);
        Assert.Contains("AAPL is listed twice.", problems);
        Assert.Contains("PMD is cash: enter it as the account's cash.", problems);
        Assert.Contains("MSFT: shares to at most 6 decimal places.", problems);
        Assert.Contains("A brokerage account's cash can't be below zero.", problems);
    }
}

/// <summary>Accounts and holdings written as the person, through their live ledger, and the pages that offer them.</summary>
public class PlayMoneyWriteTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task ACheckingAccountIsAddedToAPortfolioAsThePerson()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContextOf(Joe10);
        Assert.NotNull(context);

        var accountId = await lease.CreateAccountAsync(new NewAccountPlan(context!.TenantId, Joe10, NewAccountKind.Checking, "Everyday checking", "Bills and groceries", 4_200m), cancellationToken);

        var portfolio = LedgerProjection.FindPortfolio(lease.View, Joe10)!;
        var account = Assert.Single(portfolio.Accounts, account => account.AccountId == accountId);
        Assert.Equal(("Everyday checking", "Bills and groceries", "Deposit", true, 4_200m), (account.Name, account.Description, account.Type, account.IsPlayMoney, account.In("PMD").NetContributions));   // Play Money: nothing in the Joe 10's dollars
    }

    [Fact]
    public async Task ADescriptionIsShownUnderAPortfoliosName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContexts().Single();

        var plan = new NewPortfolioPlan(context.TenantId, "A benchmark with a longer name", context.HouseholdId, [new NewHolding("SPY", 100m, AssetType.Fund)], 0.15m, 1_000m, true, "SPY at the Joe 10's risk");
        var portfolioId = await lease.CreatePortfolioAsync(plan, cancellationToken);

        Assert.Equal(("A benchmark with a longer name", "SPY at the Joe 10's risk"), (LedgerProjection.FindPortfolio(lease.View, portfolioId)!.Name, LedgerProjection.FindPortfolio(lease.View, portfolioId)!.Description));
    }

    [Fact]
    public async Task ThePortfolioPagesPlusAddsAPortfolioOrAnAccount()
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync($"/portfolios/{Joe10}", TestContext.Current.CancellationToken);
        Assert.Contains($"href=\"portfolios/new?parent={Joe10}\"", page, StringComparison.Ordinal);
        Assert.Contains($"href=\"accounts/new?portfolio={Joe10}\"", page, StringComparison.Ordinal);

        var form = await client.GetStringAsync($"/accounts/new?portfolio={Joe10}", TestContext.Current.CancellationToken);
        Assert.Contains("New account in Joe 10", form, StringComparison.Ordinal);
        Assert.Contains("Credit card", form, StringComparison.Ordinal);
        Assert.Contains("Add account", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlayMoneyAccountOffersToEditItsHoldings()
    {
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync($"/accounts/{StandInLedger.Account}", TestContext.Current.CancellationToken);

        Assert.Contains("Edit holdings", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HoldingsEditedByHandAreSentAsOneTransaction()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var account = Guid.Parse(StandInLedger.Account);
        var context = lease!.HoldingsEditContextOf(account);
        Assert.NotNull(context);
        Assert.Equal((true, false, true), (context!.IsPlayMoney, context.IsReadOnly, context.IsGoverned));
        Assert.Equal(["AAPL", "MSFT"], context.Holdings.Select(holding => holding.Symbol));

        int before;
        lock (factory.Ledger.Writes)
        {
            before = factory.Ledger.Writes.Count;
        }

        await lease.EditHoldingsAsync(new HoldingsEditPlan(context.TenantId, account, [new HoldingTarget("AAPL", 1_000m), new HoldingTarget("MSFT", 1_100m)], context.Cash), cancellationToken);

        lock (factory.Ledger.Writes)
        {
            var (path, body) = Assert.Single(factory.Ledger.Writes.Skip(before));
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/events", path);
            var transaction = JsonSerializer.Deserialize<TransactionMessage>(body, EventMessages.Options)!;
            var outgoing = NewAccountPlanTests.Payload<ReceiveAndDeliverEvent>(Assert.Single(transaction.Events));
            Assert.Equal((DeliveryReason.TransferOut, -52m), (outgoing.Reason, outgoing.Items[0].Quantity));
        }
    }
}

/// <summary>
/// Currencies (currency-design.md): Play Money is a currency like the dollar, every value is shown in a currency at the
/// latest published rate, and a portfolio's base currency is the person's to choose.
/// </summary>
public class CurrencyTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid PlayAccount = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c1");
    private static readonly Guid PlayMoney = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c2");
    private static readonly Guid PlayAapl = Guid.Parse("4a6f6531-3020-7061-7065-7200000000c3");

    [Fact]
    public async Task EveryValueIsInACurrencyAtTheLatestRateAndTheBaseCurrencyIsThePersonsToChoose()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var dollarsBefore = LedgerProjection.FindPortfolio(lease!.View, Joe10)!.MarketValue;

        // Beside the Joe 10's dollar account: a second Play Money account holding Play Money, 50,000 PMD and 10 PMD|AAPL.
        // No route between the currencies: the published rate is zero both ways.
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        var asOf = DateTimeOffset.Parse("2026-11-13T21:35:00Z", System.Globalization.CultureInfo.InvariantCulture);
        factory.Ledger.Publish(tenantId, new LedgerSyncChanges
        {
            CurrencyRate = new() { Rows = [new CurrencyRateDto { FromCurrency = "PMD", ToCurrency = "USD", Rate = 0m }, new CurrencyRateDto { FromCurrency = "USD", ToCurrency = "PMD", Rate = 0m }] },
            Node = new() { Rows = [
                new NodeDto { NodeId = PlayAccount, DisplayName = "Play Money 2", FullName = "Play Money 2", NodeType = NodeType.Account },
                new NodeDto { NodeId = PlayMoney, DisplayName = "PMD", FullName = "Play Money Dollar", NodeType = NodeType.Asset },
                new NodeDto { NodeId = PlayAapl, DisplayName = "AAPL", FullName = "Apple Inc.", NodeType = NodeType.Asset }] },
            Account = new() { Rows = [new AccountDto { AccountId = PlayAccount, AccountType = AccountType.Brokerage, ExternalAccountId = "PAPER-100030", InstitutionId = Guid.Parse(StandInLedger.Broker) }] },
            Edge = new() { Rows = [new EdgeDto { ChildNodeId = PlayAccount, ParentNodeId = Joe10, Position = 1, Since = new DateOnly(2026, 10, 15) }] },
            Asset = new() { Rows = [
                new AssetDto { AssetId = PlayMoney, AssetType = AssetType.Cash, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "PMD" },
                new AssetDto { AssetId = PlayAapl, AssetType = AssetType.Equity, QuantityFactor = 1m, PriceFactor = 1m, QuoteCurrency = "PMD" }] },
            Symbol = new() { Rows = [
                new SymbolDto { Scheme = "Currency", Code = "PMD", Currency = "PMD", NodeId = PlayMoney },
                new SymbolDto { Scheme = "Ticker", Code = "AAPL", Currency = "PMD", NodeId = PlayAapl }] },
            EffectivePrice = new() { Rows = [
                new EffectivePriceDto { AssetId = PlayMoney, Price = 1m, Currency = "PMD", AsOf = asOf, Source = PriceSource.Market },
                new EffectivePriceDto { AssetId = PlayAapl, Price = 342.10m, Currency = "PMD", AsOf = asOf, Source = PriceSource.Market }] },
            Position = new() { Rows = [StandInLedger.Holding(PlayAccount, PlayMoney, AssetType.Cash, 50_000m, "PMD"), StandInLedger.Holding(PlayAccount, PlayAapl, AssetType.Equity, 10m, "PMD")] },
        });
        await WaitUntilAsync(() => lease.View?.Accounts.Any(account => account.AccountId == PlayAccount) == true);

        // An account has no currency (model-rules.md): it opens in its portfolio's base currency (the Joe 10's: dollars),
        // where its Play Money is worth nothing (a rate of zero), not unknown.  In Play Money it is worth 53,421 PMD.
        var play = lease.View!.Accounts.Single(account => account.AccountId == PlayAccount);
        Assert.Equal(("USD", "USD", 0m), (play.Currency, play.HomeCurrency, play.MarketValue));
        Assert.Equal(53_421m, play.In("PMD").MarketValue);
        Assert.Equal(["USD", "PMD"], play.Choices);
        var aapl = play.In("PMD").Holdings[0];
        Assert.Equal(("PMD", 342.10m, 3_421m, 1m), (aapl.SecurityCurrency, aapl.Price, aapl.MarketValue, aapl.Rate));
        Assert.Equal((342.10m, 0m, 0m), (play.Holdings.Single(holding => !holding.IsCash).Price, play.Holdings.Single(holding => !holding.IsCash).MarketValue!.Value, play.Holdings.Single(holding => !holding.IsCash).Rate!.Value));   // the price stays in PMD

        // The Joe 10, in its base currency (dollars): the Play Money counts zero.  In Play Money: the dollars count zero.  AAPL
        // and PMD|AAPL are two lines.
        var joe10 = LedgerProjection.FindPortfolio(lease.View, Joe10)!;
        Assert.Equal(("USD", "USD", dollarsBefore), (joe10.Currency, joe10.BaseCurrency, joe10.MarketValue));
        Assert.Equal(53_421m, joe10.In("PMD").MarketValue);
        Assert.Equal(2, joe10.Holdings.Count(holding => holding.Symbol == "AAPL"));
        Assert.Equal(["PMD", "USD"], joe10.Choices);

        // The page offers the choice; choosing Play Money saves it to the portfolio, and the page follows.
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("Base currency", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken), StringComparison.Ordinal);
        await lease.SetBaseCurrencyAsync(Joe10, "PMD", cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (path, body) = factory.Ledger.Writes[^1];
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/batch", path);
            Assert.Contains("\"action\":\"Update\"", body, StringComparison.Ordinal);
            Assert.Contains("\"baseCurrency\":\"PMD\"", body, StringComparison.Ordinal);
        }

        Assert.Equal(("PMD", 53_421m), (LedgerProjection.FindPortfolio(lease.View, Joe10)!.Currency, LedgerProjection.FindPortfolio(lease.View, Joe10)!.MarketValue));
        Assert.Equal(("PMD", 53_421m), (lease.View!.Accounts.Single(account => account.AccountId == PlayAccount).Currency, lease.View.Accounts.Single(account => account.AccountId == PlayAccount).MarketValue));   // the account follows its portfolio
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetBaseCurrencyAsync(Joe10, "GBP", cancellationToken));
        await lease.SetBaseCurrencyAsync(Joe10, "USD", cancellationToken);
        Assert.Equal("USD", LedgerProjection.FindPortfolio(lease.View, Joe10)!.Currency);
    }

    [Fact]
    public void CashIsALineForEachAccountAndWhatIsOwedTakesItsShareBySize()
    {
        // Banking: checking's $25,000 and the card's $18,500 owed are two lines, not one of $6,500; each line's share is its
        // size over the two together ($43,500), so they add up to 100%.  The total stays what's held less what's owed.
        HoldingView Cash(string account, decimal amount) => new(account, "USD", "US Dollar", amount, 1m, amount, null, null, true);
        var lines = LedgerProjection.AddUp([Cash("Checking", 25_000m), Cash("Mastercard", -18_500m)]);
        Assert.Equal(["Checking", "Mastercard"], lines.Select(line => line.Name));
        Assert.Equal((25_000m, -18_500m), (lines[0].MarketValue, lines[1].MarketValue));
        Assert.Equal((0.5747m, 0.4253m), (Math.Round(lines[0].Weight!.Value, 4), Math.Round(lines[1].Weight!.Value, 4)));

        // A security held in two accounts is still one line; cash in two accounts of the same name (two Play Money accounts) is one.
        var joined = LedgerProjection.AddUp([
            new HoldingView("AAPL", "AAPL", "Apple Inc.", 10m, 300m, 3_000m, null, null, false),
            new HoldingView("AAPL", "AAPL", "Apple Inc.", 10m, 300m, 3_000m, null, null, false),
            Cash("Play Money", 2_000m),
            Cash("Play Money", 2_000m)]);
        Assert.Equal([("AAPL", 6_000m, 0.6m), ("Play Money", 4_000m, 0.4m)], joined.Select(line => (line.Name, line.MarketValue!.Value, line.Weight!.Value)));
    }

    [Fact]
    public void TheBarGivesEachHoldingOfFourPercentItsOwnSegmentAndDividesTheRestOnePartEach()
    {
        // The Joe 10 on November 25: three holdings of 4% or more, seven smaller, and 71% cash.
        (string Ticker, decimal Value)[] stocks = [("NVDA", 55_728m), ("AAPL", 50_658m), ("GOOGL", 44_213m), ("MSFT", 37_641m), ("AMZN", 28_414m), ("AVGO", 17_897m), ("META", 17_345m), ("TSLA", 13_052m), ("MU", 11_639m), ("BRK-B", 11_075m)];
        HoldingView[] holdings = [.. stocks.Select(stock => new HoldingView(stock.Ticker, stock.Ticker, null, 1m, stock.Value, stock.Value, null, null, false, Currencies.PlayMoney)), new HoldingView("Play Money", "PMD", null, 712_338m, 1m, 712_338m, null, null, true, Currencies.PlayMoney)];
        var total = holdings.Sum(holding => holding.MarketValue!.Value);
        var portfolio = new PortfolioView(Guid.NewGuid(), "Joe 10", total, holdings, null, total, [], [], true, [], "Joe 10", false, [], Currency: Currencies.PlayMoney);

        var bar = PortfolioCards.Bar(portfolio);
        Assert.Equal(["NVDA", "AAPL", "GOOGL", "7 more", "Cash"], bar.Select(segment => segment.Label));
        Assert.Equal(100m, Math.Round(bar.Sum(segment => segment.Width)));   // widths true to the money
        var rest = bar[3];
        Assert.Equal(7, rest.Parts.Count);                                      // one division per holding in it
        Assert.Equal(100m, Math.Round(rest.Parts.Sum()));
        Assert.Equal(37_641m / (total - 712_338m - 55_728m - 50_658m - 44_213m) * 100m, rest.Parts[0], 2);
        Assert.Equal("MSFT $37,641\nAMZN $28,414\nAVGO $17,897\nMETA $17,345\nTSLA $13,052\nMU $11,639\nBRK-B $11,075", rest.Title);
        Assert.Equal(("GOOGL $44,213", "$44k"), (bar[2].Title, bar[2].Amount));
        Assert.All(bar.Where(segment => segment.Label != "7 more"), segment => Assert.Empty(segment.Parts));
    }

    [Fact]
    public void AmountsAreWrittenInTheirCurrency()
    {
        // Play Money is written with the dollar sign, like the dollar; any other currency with its code.
        Assert.Equal("$1,006,500", Currencies.Format(1_006_500m, "USD"));
        Assert.Equal("$1,006,500", Currencies.Format(1_006_500m, "PMD"));
        Assert.Equal("$1,006,500.25", Currencies.Format(1_006_500.25m, "PMD", 2));
        Assert.Equal("1,006,500 EUR", Currencies.Format(1_006_500m, "EUR"));
        Assert.Equal("—", Currencies.Format(null, "PMD"));
        Assert.Equal(("$830k", "$1,054k", "-$18k", "$9,999", "1,054k EUR"), (Currencies.Short(830_000m, "USD"), Currencies.Short(1_054_000m, "PMD"), Currencies.Short(-18_400m, "PMD"), Currencies.Short(9_999m, "PMD"), Currencies.Short(1_054_000m, "EUR")));
    }

    private static async Task WaitUntilAsync(Func<bool> arrived)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!arrived())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The change didn't arrive by the sync within 10 seconds.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>
/// The primary brokerage account (model-rules.md rule 4): asked for only when two tradable accounts in a portfolio hold the
/// same currency, and saved on the portfolio.
/// </summary>
public class PrimaryAccountTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid Second = Guid.Parse("4a6f6531-3020-7061-7065-7200000000d1");

    [Fact]
    public async Task TwoAccountsHoldingDollarsAskForAPrimaryAndChoosingOneSavesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.Empty(LedgerProjection.FindPortfolio(lease!.View, Joe10)!.PrimaryChoices ?? []);   // one account holds dollars

        // A second brokerage account in the Joe 10, holding dollars too.
        var tenantId = Guid.Parse(StandInLedger.Tenant);
        factory.Ledger.Publish(tenantId, new LedgerSyncChanges
        {
            Node = new() { Rows = [new NodeDto { NodeId = Second, DisplayName = "Second", FullName = "Second", NodeType = NodeType.Account }] },
            Account = new() { Rows = [new AccountDto { AccountId = Second, AccountType = AccountType.Brokerage, ExternalAccountId = "PAPER-100040", InstitutionId = Guid.Parse(StandInLedger.Broker) }] },
            Edge = new() { Rows = [new EdgeDto { ChildNodeId = Second, ParentNodeId = Joe10, Position = 1, Since = new DateOnly(2026, 10, 15) }] },
            Position = new() { Rows = [StandInLedger.Holding(Second, Guid.Parse("c392f7e0-339b-83d7-b1ff-bf8b60012fb7"), AssetType.Cash, 10_000m)] },
        });
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (LedgerProjection.FindPortfolio(lease.View, Joe10)?.PrimaryChoices is not { Count: 2 })
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The second account didn't arrive.");
            await Task.Delay(50, cancellationToken);
        }

        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("Primary brokerage account", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken), StringComparison.Ordinal);

        await lease.SetPrimaryAccountAsync(Joe10, Second, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (_, body) = factory.Ledger.Writes[^1];
            Assert.Contains($"\"primaryAccountId\":\"{Second}\"", body, StringComparison.Ordinal);
        }

        Assert.Equal(Second, LedgerProjection.FindPortfolio(lease.View, Joe10)!.PrimaryAccountId);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetPrimaryAccountAsync(Joe10, Guid.NewGuid(), cancellationToken));
    }
}

/// <summary>Members on the dashboard: a star puts a portfolio on it; an account can be added at the top level.</summary>
public class MemberTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task AStarIsTakenOffAndPutBackAsThePersonsOwnFavorite()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.True(LedgerProjection.FindPortfolio(lease!.View, Joe10)!.IsFavorite);

        await lease.SetFavoriteAsync(Joe10, false, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            var (path, body) = factory.Ledger.Writes[^1];
            Assert.Equal($"/v1/tenants/{StandInLedger.Tenant}/batch", path);
            Assert.Contains("\"action\":\"Delete\"", body, StringComparison.Ordinal);
            Assert.Contains($"\"userId\":\"{StandInLedger.MyUserId}\"", body, StringComparison.Ordinal);
            Assert.Contains("\"rowVersion\":", body, StringComparison.Ordinal);
        }

        Assert.False(LedgerProjection.FindPortfolio(lease.View, Joe10)!.IsFavorite);
        Assert.Empty(lease.View!.Favorites);

        await lease.SetFavoriteAsync(Joe10, true, cancellationToken);
        Assert.True(LedgerProjection.FindPortfolio(lease.View, Joe10)!.IsFavorite);
        Assert.Single(lease.View!.Favorites);
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetFavoriteAsync(Guid.NewGuid(), true, cancellationToken));
    }

    [Fact]
    public async Task ARestrictionIsSetAndLiftedOnlyWhereItWasSet()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.Equal(["META"], LedgerProjection.FindPortfolio(lease!.View, Joe10)!.Restricted);

        await lease.SetRestrictedAsync(Joe10, "Ticker", "msft", true, cancellationToken);
        Assert.Equal(["META", "MSFT"], LedgerProjection.FindPortfolio(lease.View, Joe10)!.Restricted);

        await lease.SetRestrictedAsync(Joe10, "Ticker", "MSFT", false, cancellationToken);
        lock (factory.Ledger.Writes)
        {
            Assert.Contains("\"action\":\"Delete\",\"table\":\"Restriction\"", factory.Ledger.Writes[^1].Body, StringComparison.Ordinal);
        }

        var restrictions = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Restrictions!;
        Assert.Equal(("META", false), (restrictions.Single().Code, restrictions.Single().IsInherited));
    }

    [Fact]
    public async Task AnAccountCanBeAddedAtTheTopLevelInNoPortfolio()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var context = lease!.NewPortfolioContexts().First();

        var accountId = await lease.CreateAccountAsync(new NewAccountPlan(context.TenantId, context.HouseholdId, NewAccountKind.Brokerage, "Charles Schwab", null, 0m), cancellationToken);

        Assert.Contains(lease.View!.Unfiled, account => account.AccountId == accountId);
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
        Assert.Matches(@"<span class=""ta-member-kind""><svg class=""ta-icon ta-node-icon""[^>]*aria-label=""Account""[\s\S]*?</svg></span>\s*<span class=""ta-member-name"">Charles Schwab ••\d{4}</span>", html);
        var form = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/accounts/new", cancellationToken));
        Assert.Contains("New account at the top level", form, StringComparison.Ordinal);
        Assert.Contains("<legend>Where is it</legend>", form, StringComparison.Ordinal);   // Play Money now; linked institutions later
        Assert.Matches(@"name=""account-institution"" disabled[^>]*>\s*<span>Charles Schwab<span class=""ta-hint-inline"">Linking comes later", form);

        // Deleting it closes it: it leaves the dashboard.  A portfolio with something in it can't be deleted.
        await lease.CloseAsync(accountId, cancellationToken);
        Assert.DoesNotContain(lease.View!.Unfiled, account => account.AccountId == accountId);
        var error = await Assert.ThrowsAsync<LedgerWriteException>(() => lease.CloseAsync(Joe10, cancellationToken));
        Assert.Equal("Joe 10 isn't empty: move or delete the member in it first.", error.Message);
    }
}
