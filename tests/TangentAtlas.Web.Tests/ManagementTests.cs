// <copyright file="ManagementTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using System.Text.Json;
using AtlasLedger.Model;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// "Managed as" (founder, November 29): Manual, Target weights or Personal index (or as the portfolio above it), each a
/// portfolio's own implicit model, saved with Commit Changes; and the General section of a member's Settings.
/// </summary>
public class ManagementTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly JsonSerializerOptions Json = CreateJson();
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");
    private static readonly Guid PortfolioId = Guid.NewGuid();
    private static readonly Guid Msft = Guid.NewGuid();
    private static readonly Guid Aapl = Guid.NewGuid();
    private static readonly Guid Nvda = Guid.NewGuid();

    private static readonly IReadOnlyDictionary<string, Guid> Listings = new Dictionary<string, Guid>
    {
        ["USD|MSFT"] = Msft,
        ["USD|AAPL"] = Aapl,
        ["USD|NVDA"] = Nvda,
    };

    private static readonly SecurityChoice[] Held =
    [
        new("MSFT", "Microsoft", AssetClass.Stocks, "USD"),
        new("AAPL", "Apple", AssetClass.Stocks, "USD"),
    ];

    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));

    [Fact]
    public void TheModesAndTheirNames()
    {
        Assert.Equal(["Manual", "Target weights", "Personal index"], Management.Modes.Select(mode => Management.Label(mode)));
        Assert.Equal("As Retirement", Management.Label(ManagedAs.AsParent, "Retirement"));
        Assert.Equal(ManagedAs.Manual, Management.Of(null));
        Assert.Equal(ManagedAs.TargetWeights, Management.Of(new ModelView("Joe 10", ModelKind.FixedWeights, CashRule.None, null, null, [], false)));
        Assert.Equal(ManagedAs.PersonalIndex, Management.Of(new ModelView("Joe 10", ModelKind.ConstantWeightIndex, CashRule.None, null, 10, [], false)));
        Assert.Equal(ManagedAs.AsParent, Management.Of(new ModelView("Joe 10", ModelKind.ConstantWeightIndex, CashRule.None, null, 10, [], true)));
        Assert.True(Management.TakesLines(ManagedAs.TargetWeights));
        Assert.All([ManagedAs.Manual, ManagedAs.PersonalIndex, ManagedAs.AsParent], mode => Assert.False(Management.TakesLines(mode)));
    }

    [Fact]
    public void ManualToTargetWeightsKeepsEverythingItHoldsAsItIs()
    {
        var rows = Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(), [new SecurityChoice("NVDA", "NVIDIA", AssetClass.Stocks, "USD")], ["USD|AAPL"], Guid.NewGuid);

        // A model of its own, named for it, fully invested (nothing governed it); its holdings with no weight, what was
        // removed a zero, what was added no weight; then the portfolio points at it.
        Assert.Equal([("Insert", "Model"), ("Insert", "Weight"), ("Insert", "Weight"), ("Insert", "Weight"), ("Update", "Portfolio")], rows.Select(row => (row.Action, row.Table)));
        var model = Row<ModelDto>(rows[0]);
        Assert.Equal(("Joe 10", ModelKind.FixedWeights, CashRule.None, NewPortfolios.Band), (model.Name, model.ModelKind, model.CashRule, model.Band));
        Assert.Equal(
            [(Aapl, (decimal?)0m), (Msft, null), (Nvda, null)],
            rows.Skip(1).Take(3).Select(Row<WeightDto>).Select(weight => (weight.AssetId, weight.Fraction)).OrderBy(line => line.AssetId == Aapl ? 0 : line.AssetId == Msft ? 1 : 2));
        Assert.Equal((model.ModelId, 4L), (Row<PortfolioDto>(rows[4]).ModelId, Row<PortfolioDto>(rows[4]).RowVersion));
    }

    [Fact]
    public void ANewModeKeepsTheRiskSettingAndLeavesTheOldModelAlone()
    {
        var weights = Thermostat();
        var rows = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25), Context(weights), [], [], Guid.NewGuid);

        Assert.Equal([("Insert", "Model"), ("Insert", "IndexModel"), ("Update", "Portfolio")], rows.Select(row => (row.Action, row.Table)));
        var model = Row<ModelDto>(rows[0]);
        Assert.NotEqual(weights.ModelId, model.ModelId);   // a model another portfolio may share is never rewritten
        Assert.Equal(
            (ModelKind.ConstantWeightIndex, CashRule.VolatilityTarget, (decimal?)0.15m, (int?)21, (decimal?)0.02m, 0.01m),
            (model.ModelKind, model.CashRule, model.VolatilityTarget, model.VolatilityWindow, model.VolatilityBand, model.Band));
        var index = Row<IndexModelDto>(rows[1]);
        Assert.Equal((model.ModelId, 25, "TA500"), (index.ModelId, index.Companies, index.IndexCode));

        // A parent's thermostat carries over to a mode of its own, too.
        var own = Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(weights, owns: false, parent: "Retirement"), [], [], Guid.NewGuid);
        Assert.Equal(CashRule.VolatilityTarget, Row<ModelDto>(own[0]).CashRule);
    }

    [Fact]
    public void APersonalIndexChangesItsCompaniesInPlace()
    {
        var index = Thermostat(ModelKind.ConstantWeightIndex);
        var row = new IndexModelDto { ModelId = index.ModelId, Companies = 10, IndexCode = "TA500", RowVersion = 3 };

        var change = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25), Context(index, index: row), [], [], Guid.NewGuid).Single();
        Assert.Equal(("Update", "IndexModel"), (change.Action, change.Table));
        Assert.Equal((25, 3L), (Row<IndexModelDto>(change).Companies, Row<IndexModelDto>(change).RowVersion));
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10), Context(index, index: row), [], [], Guid.NewGuid));
    }

    [Fact]
    public void ManualAndAsTheParentPointAtNoModel()
    {
        var manual = Management.Build(new ManagementPlan(ManagedAs.Manual), Context(Thermostat()), [], [], Guid.NewGuid).Single();
        Assert.Equal(("Update", "Portfolio", (Guid?)null), (manual.Action, manual.Table, Row<PortfolioDto>(manual).ModelId));
        Assert.Contains("\"modelId\":null", manual.Row!.Value.GetRawText(), StringComparison.Ordinal);

        var follow = Management.Build(new ManagementPlan(ManagedAs.AsParent), Context(Thermostat(), parent: "Retirement"), [], [], Guid.NewGuid).Single();
        Assert.Null(Row<PortfolioDto>(follow).ModelId);
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.Manual), Context(), [], [], Guid.NewGuid));
    }

    [Fact]
    public void WhatCantBeSaved()
    {
        // Under a portfolio with a mode, a portfolio with no model follows it: Manual can't be said in the ledger.
        Assert.Contains("As Retirement", Management.Problem(new ManagementPlan(ManagedAs.Manual), "Retirement"), StringComparison.Ordinal);
        Assert.NotNull(Management.Problem(new ManagementPlan(ManagedAs.AsParent), null));
        Assert.Null(Management.Problem(new ManagementPlan(ManagedAs.PersonalIndex, 0), null));   // December 1: none is a setting (all in cash)
        Assert.NotNull(Management.Problem(new ManagementPlan(ManagedAs.PersonalIndex, -1), null));
        Assert.NotNull(Management.Problem(new ManagementPlan(ManagedAs.PersonalIndex, 501), null));
        Assert.Null(Management.Problem(new ManagementPlan(ManagedAs.PersonalIndex, 500), null));
        Assert.Throws<ArgumentException>(() => Management.Build(new ManagementPlan(ManagedAs.Manual), Context(parent: "Retirement"), [], [], Guid.NewGuid));

        // Target weights to target weights is a change of lines: Commit Changes saves those as before.
        Assert.Throws<ArgumentException>(() => Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(Thermostat()), [], [], Guid.NewGuid));
    }

    [Fact]
    public async Task TheJoe10BecomesAPersonalIndexThenManualThenTargetWeightsAgainAndItsGeneralSettingsChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var before = LedgerProjection.FindPortfolio(lease!.View, Joe10)!;

        await lease.SetManagementAsync(Joe10, new ManagementPlan(ManagedAs.PersonalIndex, 10), [], [], cancellationToken);
        var index = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!;
        Assert.Equal((ModelKind.ConstantWeightIndex, (int?)10, false), (index.Kind, index.Companies, index.IsInherited));

        await lease.SetManagementAsync(Joe10, new ManagementPlan(ManagedAs.PersonalIndex, 25), [], [], cancellationToken);
        Assert.Equal(25, LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!.Companies);

        await lease.SetManagementAsync(Joe10, new ManagementPlan(ManagedAs.Manual), [], [], cancellationToken);
        Assert.Null(LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model);

        await lease.SetManagementAsync(Joe10, new ManagementPlan(ManagedAs.TargetWeights), [], [], cancellationToken);
        var weights = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!;
        Assert.Equal(ModelKind.FixedWeights, weights.Kind);
        Assert.All(weights.Lines, line => Assert.Null(line.Fraction));   // everything held as it is
        Assert.Equal(
            before.Holdings.Where(holding => !holding.IsCash).Select(holding => holding.Symbol).Order(StringComparer.Ordinal),
            weights.Lines.Select(line => line.Symbol).Order(StringComparer.Ordinal));

        // Settings, General: name, description and base currency, in one batch.
        await lease.SetGeneralAsync(Joe10, "Joe Ten", "The ten largest", "USD", cancellationToken);
        var renamed = LedgerProjection.FindPortfolio(lease.View, Joe10)!;
        Assert.Equal(("Joe Ten", "The ten largest"), (renamed.Name, renamed.Description));
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetGeneralAsync(Joe10, " ", null, "USD", cancellationToken));
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetGeneralAsync(Joe10, "Joe Ten", null, "GBP", cancellationToken));
        await lease.SetGeneralAsync(Joe10, before.Name, before.Description, before.BaseCurrency, cancellationToken);
    }

    [Fact]
    public async Task EveryMemberHasOneSettingsPageWithItsOwnSections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        factory.Ledger.IsMember = true;
        using var client = factory.CreateClient();

        // A portfolio: General only, with its name, description and base currency; the way back is its own page.
        var portfolio = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/portfolios/{Joe10}/settings", cancellationToken));
        Assert.Contains(">General</a>", portfolio, StringComparison.Ordinal);
        Assert.DoesNotContain(">Connection</a>", portfolio, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"portfolios/{Joe10}\">Joe 10</a>", portfolio, StringComparison.Ordinal);
        Assert.Contains("<li aria-current=\"page\">Settings</li>", portfolio, StringComparison.Ordinal);
        Assert.Contains("Base currency", portfolio, StringComparison.Ordinal);
        Assert.Contains("value=\"Joe 10\"", portfolio, StringComparison.Ordinal);

        // An account: General (no base currency: an account has none; its type, as a fact), then Connection.
        var account = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/{StandInLedger.Account}/settings", cancellationToken));
        Assert.Matches(@">General</a>\s*<a [^>]*>Connection</a>", account);
        Assert.DoesNotContain("Base currency", account, StringComparison.Ordinal);
        Assert.Contains("<dt>Type</dt>", account, StringComparison.Ordinal);
        var connection = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/accounts/{StandInLedger.Account}/settings/connection", cancellationToken));
        Assert.Contains("<dt>Connection</dt><dd>Simulated (Play Money)</dd>", connection, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\">Connection</a>", connection, StringComparison.Ordinal);

        // Each member's own card has its ⋯ (Settings, Delete), and Members has Settings after Open.
        var page = await client.GetStringAsync($"/accounts/{StandInLedger.Account}", cancellationToken);
        Assert.Matches($@"aria-label=""Actions for [^""]+""[\s\S]*?href=""accounts/{StandInLedger.Account}/settings""><svg[\s\S]*?</svg>Settings</a>\s*<button[^>]*><svg[\s\S]*?</svg>Delete</button>", page);
        Assert.Matches($@"href=""accounts/{StandInLedger.Account}""><svg[\s\S]*?</svg>Open</a>\s*<a role=""menuitem"" class=""ta-menu-with-icon"" href=""accounts/{StandInLedger.Account}/settings""><svg[\s\S]*?</svg>Settings</a>", await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken));

        // Someone else's, or nothing: not one of yours.
        Assert.Contains("Not one of yours", await client.GetStringAsync($"/accounts/{Guid.NewGuid()}/settings", cancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APortfoliosCardShowsItsOwnersDescriptionThenTangentAtlassLine()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        factory.Ledger.IsMember = true;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var before = LedgerProjection.FindPortfolio(lease!.View, Joe10)!;
        await lease.SetGeneralAsync(Joe10, before.Name, "The kids' college fund", before.BaseCurrency, cancellationToken);
        try
        {
            using var client = factory.CreateClient();
            foreach (var path in new[] { "/dashboard", $"/portfolios/{Joe10}" })
            {
                var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(path, cancellationToken));
                var reminder = html.IndexOf(">The kids' college fund</p>", StringComparison.Ordinal);
                var status = html.IndexOf("<p class=\"ta-portfolio-status\">", StringComparison.Ordinal);
                Assert.True(reminder > 0, path);
                Assert.True(status > reminder, path);   // the person's words first, then Tangent Atlas's
            }
        }
        finally
        {
            await lease.SetGeneralAsync(Joe10, before.Name, before.Description, before.BaseCurrency, cancellationToken);
        }
    }

    [Fact]
    public async Task AnAccountsGeneralSettingsSaveItsNameButNoCurrency()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var accountId = Guid.Parse(StandInLedger.Account);
        var before = lease!.View!.Portfolios.SelectMany(Accounts).First(account => account.AccountId == accountId);

        await lease.SetGeneralAsync(accountId, "Play Money", "For trying things", null, cancellationToken);
        var after = lease.View!.Portfolios.SelectMany(Accounts).First(account => account.AccountId == accountId);
        Assert.Equal(("Play Money", "For trying things"), (after.Name, after.Description));
        await Assert.ThrowsAsync<LedgerWriteException>(() => lease.SetGeneralAsync(accountId, "Play Money", null, "USD", cancellationToken));
        await lease.SetGeneralAsync(accountId, before.Name, before.Description, null, cancellationToken);

        static IEnumerable<AccountView> Accounts(PortfolioView portfolio) => portfolio.Accounts.Concat(portfolio.Portfolios.SelectMany(Accounts));
    }

    [Fact]
    public void TurningTheRiskDialRewritesItsOwnModelsTargetOnly()
    {
        var weights = Thermostat();

        var row = Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.TargetWeights, null, new RiskChange(0.2m)), Context(weights), [], [], Guid.NewGuid).Single());

        Assert.Equal((weights.ModelId, CashRule.VolatilityTarget, 0.2m, 21, 0.02m, 0.01m, weights.Name), (row.ModelId, row.CashRule, row.VolatilityTarget, row.VolatilityWindow, row.VolatilityBand, row.Band, row.Name));

        var off = Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.TargetWeights, null, new RiskChange(null)), Context(weights), [], [], Guid.NewGuid).Single());
        Assert.Equal((CashRule.None, (decimal?)null), (off.CashRule, off.VolatilityTarget));

        // The same target is no change; without a turn, target weights it already has still takes its lines elsewhere.
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.TargetWeights, null, new RiskChange(0.15m)), Context(weights), [], [], Guid.NewGuid));
        Assert.Throws<ArgumentException>(() => Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(weights), [], [], Guid.NewGuid));
    }

    [Fact]
    public void ARiskDialTurnedFromFullyInvestedGetsTheThermostatsWindow()
    {
        var full = Thermostat();
        full.CashRule = CashRule.None;
        full.VolatilityTarget = null;
        full.VolatilityWindow = null;

        var row = Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.TargetWeights, null, new RiskChange(0.12m)), Context(full), [], [], Guid.NewGuid).Single());

        Assert.Equal((CashRule.VolatilityTarget, 0.12m, 21), (row.CashRule, row.VolatilityTarget, row.VolatilityWindow));
    }

    [Fact]
    public void APersonalIndexTakesItsCompaniesAndItsRiskInOneCommit()
    {
        var index = Thermostat(ModelKind.ConstantWeightIndex);
        var row = new IndexModelDto { ModelId = index.ModelId, Companies = 10, IndexCode = Management.IndexCode, RowVersion = 7 };

        var rows = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, new RiskChange(0.1m)), Context(index, index: row), [], [], Guid.NewGuid);

        Assert.Equal(["IndexModel", "Model"], rows.Select(operation => operation.Table));
        Assert.Equal(25, Row<IndexModelDto>(rows[0]).Companies);
        Assert.Equal(0.1m, Row<ModelDto>(rows[1]).VolatilityTarget);
    }

    [Fact]
    public void ANewModeTakesTheDialsTarget()
    {
        var rows = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, new RiskChange(0.18m)), Context(Thermostat()), [], [], Guid.NewGuid);

        var model = Row<ModelDto>(rows.First(operation => operation.Table == "Model"));
        Assert.Equal((ModelKind.ConstantWeightIndex, CashRule.VolatilityTarget, 0.18m), (model.ModelKind, model.CashRule, model.VolatilityTarget));
    }

    [Fact]
    public async Task ThePortfolioPageHasTheDialsAndTheCardsTwoSections()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        factory.Ledger.IsMember = true;
        using var client = factory.CreateClient();

        var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken));

        Assert.Matches(@"role=""slider""[^>]*aria-label=""Volatility target""", html);
        var actual = html.IndexOf("<h3 class=\"ta-stat-title\">Actual</h3>", StringComparison.Ordinal);
        var history = html.IndexOf("<h3 class=\"ta-stat-title\">Five Year History</h3>", StringComparison.Ordinal);
        Assert.True(actual > 0 && history > actual);
        Assert.DoesNotContain("<h3 class=\"ta-stat-title\">", await client.GetStringAsync("/dashboard", cancellationToken), StringComparison.Ordinal);   // the dashboard's card: one row, as before
    }

    private static ManagementContext Context(ModelDto? governing = null, bool owns = true, IndexModelDto? index = null, string? parent = null) =>
        new(new PortfolioDto { PortfolioId = PortfolioId, ModelId = owns ? governing?.ModelId : null, BaseCurrency = null, RowVersion = 4 }, "Joe 10", governing, owns && governing is not null, index, parent, Held, Listings);

    private static ModelDto Thermostat(ModelKind kind = ModelKind.FixedWeights) => new()
    {
        ModelId = Guid.NewGuid(),
        Name = "Joe 10",
        ModelKind = kind,
        CashRule = CashRule.VolatilityTarget,
        VolatilityTarget = 0.15m,
        VolatilityWindow = 21,
        VolatilityBand = 0.02m,
        Band = 0.01m,
    };

    private static T Row<T>(LedgerScriptOperation operation) => operation.Row!.Value.Deserialize<T>(Json)!;

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }
}
