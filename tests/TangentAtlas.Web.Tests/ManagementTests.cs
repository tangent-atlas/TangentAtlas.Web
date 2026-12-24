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
        Assert.Equal(ManagedAs.Manual, Management.Of(new ModelView("Joe 10", ModelKind.Manual, CashRule.None, null, null, [], false)));   // stated, not inferred (December 15)
        Assert.All([ManagedAs.TargetWeights, ManagedAs.Manual], mode => Assert.True(Management.TakesLines(mode)));
        Assert.All([ManagedAs.PersonalIndex, ManagedAs.AsParent], mode => Assert.False(Management.TakesLines(mode)));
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
    public void TargetWeightsAfterManualTradeAtTheUsualBand()
    {
        // Founder, December 24: a Manual model's band is 0, as it never trades; carried over, every small drift would trade.
        var manual = Thermostat(ModelKind.Manual);
        manual.Band = 0m;
        Assert.Equal(NewPortfolios.Band, Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(manual), [], [], Guid.NewGuid)[0]).Band);

        // Any other model's band is kept.
        Assert.Equal(0.01m, Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(Thermostat(ModelKind.ConstantWeightIndex)), [], [], Guid.NewGuid)[0]).Band);
    }

    [Fact]
    public void WeightsSetBeforeTargetWeightsAreCommittedGoWithThem()
    {
        // Founder, December 24: the weight dial works as soon as Target weights is chosen, for a holding and for one being added.
        var weights = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["USD|NVDA"] = 0.125m, ["USD|MSFT"] = 0.6m };
        var rows = Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(), [new SecurityChoice("NVDA", "NVIDIA", AssetClass.Stocks, "USD")], [], Guid.NewGuid, weights);

        Assert.Equal(
            [(Aapl, null), (Msft, 0.6m), (Nvda, (decimal?)0.125m)],
            rows.Where(row => row.Table == "Weight").Select(Row<WeightDto>).Select(weight => (weight.AssetId, weight.Fraction)).OrderBy(line => line.AssetId == Aapl ? 0 : line.AssetId == Msft ? 1 : 2));

        // Manual trades nothing, so it takes none.
        Assert.All(Management.Build(new ManagementPlan(ManagedAs.Manual), Context(Thermostat()), [], [], Guid.NewGuid, weights).Where(row => row.Table == "Weight"), row => Assert.Null(Row<WeightDto>(row).Fraction));
    }

    [Fact]
    public void ANewPersonalIndexStartsAtZeroInPlayMoneyAndLeavesTheOldModelAlone()
    {
        var weights = Thermostat();
        var rows = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25), Context(weights), [], [], Guid.NewGuid);

        Assert.Equal([("Insert", "Model"), ("Insert", "IndexModel"), ("Update", "Portfolio")], rows.Select(row => (row.Action, row.Table)));
        var model = Row<ModelDto>(rows[0]);
        Assert.NotEqual(weights.ModelId, model.ModelId);   // a model another portfolio may share is never rewritten
        Assert.Equal((ModelKind.ConstantWeightIndex, CashRule.None, 0.005m), (model.ModelKind, model.CashRule, model.Band));   // §20's band, not the old model's 1%

        // The thermostat's setting is the index's (model 1.2): 0% until turned (founder, December 6).  The reserve asset is
        // the portfolio's, and pointing the portfolio at its new model keeps it (founder, December 8).
        var index = Row<IndexModelDto>(rows[1]);
        Assert.Equal((model.ModelId, 25, "TA500", 0m), (index.ModelId, index.Companies, index.IndexCode, index.VolatilityTarget));
        var sgov = Guid.NewGuid();
        var withReserve = Context(weights) with { Portfolio = new PortfolioDto { PortfolioId = PortfolioId, ModelId = weights.ModelId, ReserveAssetId = sgov, RowVersion = 4 } };
        var pointed = Row<PortfolioDto>(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25), withReserve, [], [], Guid.NewGuid)[^1]);
        Assert.Equal(sgov, pointed.ReserveAssetId);

        // A mode of its own under a parent is fully invested target weights: no thermostat there.
        var own = Management.Build(new ManagementPlan(ManagedAs.TargetWeights), Context(weights, owns: false, parent: "Retirement"), [], [], Guid.NewGuid);
        Assert.Equal((ModelKind.FixedWeights, CashRule.None), (Row<ModelDto>(own[0]).ModelKind, Row<ModelDto>(own[0]).CashRule));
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
    public void RankedByIsTheIndexsOwnRowWithItsOtherSettings()
    {
        // Founder, December 15: "Ranked by" writes IndexModel.IndexCode, with the companies and the risk, in one update.
        var index = Thermostat(ModelKind.ConstantWeightIndex);
        var row = new IndexModelDto { ModelId = index.ModelId, Companies = 10, IndexCode = Management.IndexCode, VolatilityTarget = 0.15m, RowVersion = 4 };

        var change = Row<IndexModelDto>(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, new RiskChange(0.18m), Management.QualityIndexCode), Context(index, index: row), [], [], Guid.NewGuid).Single());
        Assert.Equal((Management.QualityIndexCode, 25, 0.18m, 4L), (change.IndexCode, change.Companies, change.VolatilityTarget, change.RowVersion));

        // The ranking alone is a change; the same ranking, or none said, is not.
        Assert.Equal(Management.QualityIndexCode, Row<IndexModelDto>(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10, null, Management.QualityIndexCode), Context(index, index: row), [], [], Guid.NewGuid).Single()).IndexCode);
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10, null, Management.IndexCode), Context(index, index: row), [], [], Guid.NewGuid));
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10), Context(index, index: row), [], [], Guid.NewGuid));

        // A new personal index takes the ranking chosen, or market value.
        var chosen = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, null, Management.QualityIndexCode), Context(), [], [], Guid.NewGuid).Where(operation => operation.Table == "IndexModel").Select(Row<IndexModelDto>).Single();
        var plain = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25), Context(), [], [], Guid.NewGuid).Where(operation => operation.Table == "IndexModel").Select(Row<IndexModelDto>).Single();
        Assert.Equal((Management.QualityIndexCode, Management.IndexCode), (chosen.IndexCode, plain.IndexCode));
    }

    [Fact]
    public void TheRankingsAreNamedForWhatTheyRankBy()
    {
        // Founder, December 16: "Size" (market value, the default) and "Quality" (profitability).
        Assert.Equal(["Size", "Quality"], Management.Rankings.Select(ranking => ranking.Label));
        Assert.Equal([Management.IndexCode, Management.QualityIndexCode], Management.Rankings.Select(ranking => ranking.Code));
        Assert.Equal("Size", Management.RankingLabel(null));
        Assert.Equal("Quality", Management.RankingLabel("ta500q"));
        Assert.Equal("SP500", Management.RankingLabel("SP500"));
    }

    [Fact]
    public void ManualHasAManualModelAndAsTheParentPointsAtNone()
    {
        // Manual is a Manual model of its own (founder, December 15): what it holds and what was added are lines with no
        // weight, what was removed is left out (never a zero: nothing is sold), and the portfolio points at it.
        var manual = Management.Build(new ManagementPlan(ManagedAs.Manual), Context(Thermostat()), [new SecurityChoice("NVDA", "NVIDIA", AssetClass.Stocks, "USD")], ["USD|AAPL"], Guid.NewGuid);
        Assert.Equal([("Insert", "Model"), ("Insert", "Weight"), ("Insert", "Weight"), ("Update", "Portfolio")], manual.Select(row => (row.Action, row.Table)));
        var model = Row<ModelDto>(manual[0]);
        Assert.Equal((ModelKind.Manual, 0m), (model.ModelKind, model.Band));
        Assert.Equal([(Msft, (decimal?)null), (Nvda, null)], manual.Skip(1).Take(2).Select(Row<WeightDto>).Select(weight => (weight.AssetId, weight.Fraction)).OrderBy(line => line.AssetId == Msft ? 0 : 1));
        Assert.Equal(model.ModelId, Row<PortfolioDto>(manual[3]).ModelId);

        // A portfolio Manual from before (no model at all) gets one the same way; one that has its Manual model commits lines.
        Assert.Equal(ModelKind.Manual, Row<ModelDto>(Management.Build(new ManagementPlan(ManagedAs.Manual), Context(), [], [], Guid.NewGuid)[0]).ModelKind);
        Assert.Throws<ArgumentException>(() => Management.Build(new ManagementPlan(ManagedAs.Manual), Context(Thermostat(ModelKind.Manual)), [], [], Guid.NewGuid));

        var follow = Management.Build(new ManagementPlan(ManagedAs.AsParent), Context(Thermostat(), parent: "Retirement"), [], [], Guid.NewGuid).Single();
        Assert.Null(Row<PortfolioDto>(follow).ModelId);
        Assert.Contains("\"modelId\":null", follow.Row!.Value.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void AChangeOfModeKeepsTheZeroShareAllocationsButNotAPersonalIndexsCompanies()
    {
        ModelLineView[] lines = [new("NVDA", "USD", AssetClass.Stocks, null), new("AAPL", "USD", AssetClass.Stocks, 0m), new("MSFT", "USD", AssetClass.Stocks, 0.2m)];
        SecurityChoice[] held = [new("MSFT", "Microsoft", AssetClass.Stocks, "USD")];

        // NVDA (0 shares) is kept, AAPL (being sold) isn't, MSFT once.
        Assert.Equal(["MSFT", "NVDA"], Management.Kept(held, new ModelView("Joe 10", ModelKind.Manual, CashRule.None, null, null, lines, false)).Select(choice => choice.Symbol));
        Assert.Equal(["MSFT", "NVDA"], Management.Kept(held, new ModelView("Joe 10", ModelKind.FixedWeights, CashRule.None, null, null, lines, false)).Select(choice => choice.Symbol));
        Assert.Equal(["MSFT"], Management.Kept(held, new ModelView("Joe 10", ModelKind.ConstantWeightIndex, CashRule.None, null, 10, lines, false)).Select(choice => choice.Symbol));
        Assert.Equal(["MSFT"], Management.Kept(held, new ModelView("Retirement", ModelKind.Manual, CashRule.None, null, null, lines, true)).Select(choice => choice.Symbol));
    }

    [Fact]
    public void AManualModelTakesNoWeightsAndARemovedPlaceholderIsDeleted()
    {
        var modelId = Guid.NewGuid();
        var model = new ModelView("Joe 10", ModelKind.Manual, CashRule.None, null, null, [new ModelLineView("NVDA", "USD", AssetClass.Stocks, null, Nvda, 7)], false, modelId);

        var rows = ModelChanges.Build(model, [new SecurityChoice("AAPL", "Apple", AssetClass.Stocks, "USD")], ["USD|NVDA", "USD|MSFT"], Listings, Guid.NewGuid, new Dictionary<string, decimal> { ["USD|AAPL"] = 0.5m });

        // AAPL in with no weight (a weight typed is ignored), NVDA's line deleted, MSFT (held, never a line) untouched.
        Assert.Equal([("Delete", "Weight"), ("Insert", "Weight")], rows.Select(row => (row.Action, row.Table)));
        Assert.Equal((7L, (Aapl, (decimal?)null)), (rows[0].RowVersion, (Row<WeightDto>(rows[1]).AssetId, Row<WeightDto>(rows[1]).Fraction)));
        Assert.True(model.TakesLines);
        Assert.False(model.TakesWeights);
    }

    [Fact]
    public void ACurrencyIsALineLikeAnyOtherUnderItsFixedId()
    {
        var modelId = Guid.NewGuid();
        var empty = new ModelView("Paper", ModelKind.Manual, CashRule.None, null, null, [], false, modelId);
        SecurityChoice cash = new("PMD", "Play Money Dollar", AssetClass.Cash, "PMD");

        // Added: one line, and no new listing.  Added again: nothing.  Removed: the line is deleted, under target weights too.
        var row = Assert.Single(ModelChanges.Build(empty, [cash], [], Listings, Guid.NewGuid));
        Assert.Equal(("Insert", "Weight", CurrencyAssets.PlayMoneyId, (decimal?)null), (row.Action, row.Table, Row<WeightDto>(row).AssetId, Row<WeightDto>(row).Fraction));
        var held = empty with { Lines = [new ModelLineView("PMD", "PMD", AssetClass.Cash, null, CurrencyAssets.PlayMoneyId, 3)] };
        Assert.Empty(ModelChanges.Build(held, [cash], [], Listings, Guid.NewGuid));
        Assert.Equal("Delete", Assert.Single(ModelChanges.Build(held, [], [Workspace.KeyOf(cash)], Listings, Guid.NewGuid)).Action);
        Assert.Equal("Delete", Assert.Single(ModelChanges.Build(held with { Kind = ModelKind.FixedWeights }, [], [Workspace.KeyOf(cash)], Listings, Guid.NewGuid)).Action);

        // On the page: a tile of its own with nothing held, removable; once cash is held, the holding's alone.
        var portfolio = new PortfolioView(Guid.NewGuid(), "Paper", 0m, [], null, 0m, [], [], false, [], null, false, [], Model: held);
        var line = Assert.Single(Assert.Single(Workspace.Groups(portfolio, [], new HashSet<string>())).Lines);
        Assert.Equal(("Play Money Dollar", true, true), (line.Name, line.IsCash, line.IsUnheldCash));
        Assert.Single(Assert.Single(Workspace.Groups(portfolio, [cash], new HashSet<string>())).Lines);
        Assert.Equal([cash.Symbol], Management.Kept([], held).Select(choice => choice.Symbol));   // a change of mode keeps it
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
        var manual = LedgerProjection.FindPortfolio(lease.View, Joe10)!.Model!;   // a Manual model of its own (December 15)
        Assert.Equal((ModelKind.Manual, ManagedAs.Manual), (manual.Kind, Management.Of(manual)));
        Assert.All(manual.Lines, line => Assert.Null(line.Fraction));   // what it holds, never traded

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
            var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/dashboard", cancellationToken));
            var reminder = html.IndexOf(">The kids' college fund</p>", StringComparison.Ordinal);
            var status = html.IndexOf("<p class=\"ta-portfolio-status\">", StringComparison.Ordinal);
            Assert.True(reminder > 0);
            Assert.True(status > reminder);   // the person's words first, then Tangent Atlas's

            // Its own page: the description, but no status line, since the Strategy card shows the same settings (founder,
            // December 8).
            var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken));
            Assert.Contains(">The kids' college fund</p>", page, StringComparison.Ordinal);
            Assert.DoesNotContain("ta-portfolio-status", page, StringComparison.Ordinal);
            Assert.Contains(">Strategy</h2>", page, StringComparison.Ordinal);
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
    public void TheDialIsTheIndexsOwnRow()
    {
        var model = Thermostat(ModelKind.ConstantWeightIndex);
        var row = new IndexModelDto { ModelId = model.ModelId, Companies = 10, IndexCode = Management.IndexCode, VolatilityTarget = 0.15m, RowVersion = 7 };

        var turned = Row<IndexModelDto>(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10, new RiskChange(0.2m)), Context(model, index: row), [], [], Guid.NewGuid).Single());
        Assert.Equal((0.2m, 10, 7L), (turned.VolatilityTarget, turned.Companies, turned.RowVersion));

        // The same setting is no change; target weights have no dial to turn.
        Assert.Empty(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 10, new RiskChange(0.15m)), Context(model, index: row), [], [], Guid.NewGuid));
        Assert.Throws<ArgumentException>(() => Management.Build(new ManagementPlan(ManagedAs.TargetWeights, null, new RiskChange(0.2m)), Context(Thermostat()), [], [], Guid.NewGuid));
    }

    [Fact]
    public void APersonalIndexTakesItsCompaniesAndItsRiskInOneCommit()
    {
        var index = Thermostat(ModelKind.ConstantWeightIndex);
        var row = new IndexModelDto { ModelId = index.ModelId, Companies = 10, IndexCode = Management.IndexCode, VolatilityTarget = 0.15m, RowVersion = 7 };

        var change = Row<IndexModelDto>(Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, new RiskChange(0.1m)), Context(index, index: row), [], [], Guid.NewGuid).Single());

        Assert.Equal((25, 0.1m), (change.Companies, change.VolatilityTarget));
    }

    [Fact]
    public void ANewModeTakesTheDialsTarget()
    {
        var rows = Management.Build(new ManagementPlan(ManagedAs.PersonalIndex, 25, new RiskChange(0.18m)), Context(Thermostat()), [], [], Guid.NewGuid);

        var model = Row<ModelDto>(rows.First(operation => operation.Table == "Model"));
        var index = Row<IndexModelDto>(rows.First(operation => operation.Table == "IndexModel"));
        Assert.Equal((ModelKind.ConstantWeightIndex, CashRule.None, 0.18m), (model.ModelKind, model.CashRule, index.VolatilityTarget));
    }

    [Fact]
    public async Task ThePortfolioPageHasTheCardsTwoSectionsAndTargetWeightsOneDial()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        factory.Ledger.IsMember = true;
        using var client = factory.CreateClient();

        var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/portfolios/{Joe10}", cancellationToken));

        // The Joe 10 is managed by target weights: one dial, for the weight of the holding selected (founder, December 24),
        // and off until one is; no volatility dial (founder, December 2: that is the personal index's).
        var dial = Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, @"role=""slider""[^>]*>").AsEnumerable()).Value;
        Assert.Contains("aria-label=\"Weight\"", dial, StringComparison.Ordinal);
        Assert.Contains("aria-disabled=\"true\"", dial, StringComparison.Ordinal);
        Assert.Contains("Select a holding to set its weight: a share of the whole portfolio, the cash the rest.", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Select AAPL\"", html, StringComparison.Ordinal);   // a click selects; its menu still opens it

        // With no description, its place offers one (founder, December 24: the description is on the Summary).
        Assert.Contains($"href=\"portfolios/{Joe10}/settings\">Add a description</a>", html, StringComparison.Ordinal);
        var actual = html.IndexOf("<span class=\"ta-stat-title\">Actual</span>", StringComparison.Ordinal);
        var history = System.Text.RegularExpressions.Regex.Match(html, @"<span class=""ta-stat-title""( title=""[^""]*"")?>Five Year History</span>");
        Assert.True(actual > 0 && history.Success && history.Index > actual);

        // Its days on hover over the heading, when there are figures (founder, December 8).
        if (history.Groups[1].Success)
        {
            Assert.Matches(@" title=""[A-Z][a-z]+ \d{1,2}, \d{4} – [A-Z][a-z]+ \d{1,2}, \d{4}""", System.Net.WebUtility.HtmlDecode(history.Groups[1].Value));
        }

        // The dashboard's card: the Actual figures alone, unnamed (founder, December 18).
        var dashboard = await client.GetStringAsync("/dashboard", cancellationToken);
        Assert.DoesNotContain("<span class=\"ta-stat-title\">Actual</span>", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("Five Year History", dashboard, StringComparison.Ordinal);
    }

    private static ManagementContext Context(ModelDto? governing = null, bool owns = true, IndexModelDto? index = null, string? parent = null) =>
        new(new PortfolioDto { PortfolioId = PortfolioId, ModelId = owns ? governing?.ModelId : null, BaseCurrency = null, RowVersion = 4 }, "Joe 10", governing, owns && governing is not null, index, parent, Held, Listings);

    private static ModelDto Thermostat(ModelKind kind = ModelKind.FixedWeights) => new()
    {
        ModelId = Guid.NewGuid(),
        Name = "Joe 10",
        ModelKind = kind,
        CashRule = CashRule.None,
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
