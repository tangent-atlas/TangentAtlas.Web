// <copyright file="Management.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// How a portfolio is managed (founder, November 29): one of three modes, chosen on its page in "Managed as" and saved with
/// Commit Changes.  Each mode is a portfolio's own implicit model: no model names until there is a library to choose from.
/// </summary>
public enum ManagedAs
{
    /// <summary>Nothing is traded: the person makes every trade (the order ticket comes with the broker connection).</summary>
    Manual,

    /// <summary>The person's own weights, kept by the band: sold when a holding grows past its weight, bought when it shrinks.</summary>
    TargetWeights,

    /// <summary>The largest US companies by market value, less the restricted ones: a Constant Weight index.</summary>
    PersonalIndex,

    /// <summary>Managed by the nearest portfolio above it that has a model, as that one is.</summary>
    AsParent,
}

/// <summary>
/// The modes, their names, and the rows a change of mode writes.  A change never rewrites a model another portfolio may
/// share: the portfolio gets a new model of its own (its risk setting carried over), and the old one is left as it was.
/// </summary>
public static class Management
{
    /// <summary>
    /// The index a new personal index follows: the TA500 rules (US head office, no depositary receipts, 12 months of trading,
    /// NYSE and Nasdaq), ranked by full market value.
    /// </summary>
    public const string IndexCode = "TA500";

    /// <summary>
    /// The index ranked by quality (the Joe 100 by Quality's rule: the 200 largest by gross profit to assets, or return on assets
    /// for banks and insurers, from the SEC filings made by the ranking day), offered once the ledger keeps its rankings.
    /// </summary>
    public const string QualityIndexCode = "TA500Q";

    /// <summary>A new personal index's companies, until the person chooses (the Joe 10's).</summary>
    public const int DefaultCompanies = 10;

    /// <summary>The most companies a personal index can hold: the whole index.</summary>
    public const int MaximumCompanies = 500;

    /// <summary>Gets the three modes, in the order the drop-down lists them.</summary>
    public static IReadOnlyList<ManagedAs> Modes { get; } = [ManagedAs.Manual, ManagedAs.TargetWeights, ManagedAs.PersonalIndex];

    /// <summary>
    /// Gets what a personal index may be ranked by, in the order "Ranked by" lists them, with the name it says (founder, December
    /// 16: "Size", the default, by full market value; and "Quality", by profitability, the ledger's TA500Q).  Switching changes
    /// the whole universe: with N companies, Size holds the N largest and Quality the N most profitable of the 200 largest.  An
    /// index is offered only once the ledger has rankings for it; until then it is listed but can't be chosen.
    /// </summary>
    public static IReadOnlyList<(string Code, string Label)> Rankings { get; } = [(IndexCode, "Size"), (QualityIndexCode, "Quality")];

    /// <summary>A mode's name, as the drop-down and the status line say it.</summary>
    public static string Label(ManagedAs mode, string? parent = null) => mode switch
    {
        ManagedAs.Manual => "Manual",
        ManagedAs.TargetWeights => "Target weights",
        ManagedAs.PersonalIndex => "Personal index",
        _ => parent is null ? "As the portfolio above it" : $"As {parent}",
    };

    /// <summary>A ranking's name, as "Ranked by" says it; the code itself for one the website doesn't know.</summary>
    public static string RankingLabel(string? code) =>
        Rankings.FirstOrDefault(ranking => string.Equals(ranking.Code, code ?? IndexCode, StringComparison.OrdinalIgnoreCase)).Label ?? code ?? IndexCode;

    /// <summary>
    /// The mode a portfolio is in now, from the model that governs it: its kind says so (founder, December 15: a Manual
    /// model, not a missing one).  A portfolio with no model at all is one made before that, read as Manual.
    /// </summary>
    public static ManagedAs Of(ModelView? model) => model switch
    {
        null => ManagedAs.Manual,
        { IsInherited: true } => ManagedAs.AsParent,
        { Kind: ModelKind.Manual } => ManagedAs.Manual,
        { Kind: ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex } => ManagedAs.PersonalIndex,
        _ => ManagedAs.TargetWeights,
    };

    /// <summary>
    /// Whether a mode takes the holdings the person adds and removes on the page: target weights, and Manual (founder,
    /// December 15: a security dragged onto a Manual portfolio is an allocation of 0 shares, a line with no weight).
    /// </summary>
    public static bool TakesLines(ManagedAs mode) => mode is ManagedAs.TargetWeights or ManagedAs.Manual;

    /// <summary>
    /// What a change of mode keeps, each with no weight: what the portfolio holds, and the lines of its own model of target
    /// weights or Manual model that aren't being sold (a 0-share allocation is kept: founder, December 15).  A personal
    /// index's lines are the ranking's, not the person's, so only what it holds is kept from one.
    /// </summary>
    public static IReadOnlyList<SecurityChoice> Kept(IEnumerable<SecurityChoice> holdings, ModelView? model)
    {
        ArgumentNullException.ThrowIfNull(holdings);
        var lines = model is { IsInherited: false, Kind: ModelKind.FixedWeights or ModelKind.Manual }
            ? model.Lines.Where(line => line.Fraction != 0m).Select(line => new SecurityChoice(line.Symbol, line.Symbol, line.Class, line.SecurityCurrency))
            : [];
        return [.. holdings.Concat(lines).DistinctBy(Workspace.KeyOf)];
    }

    /// <summary>What is wrong with a plan, in the person's words; null when it can be saved.</summary>
    public static string? Problem(ManagementPlan plan, string? parent)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Mode switch
        {
            ManagedAs.Manual when parent is not null => $"{parent} manages what's in it. Choose \"As {parent}\", or a mode of its own.",
            ManagedAs.AsParent when parent is null => "There's no portfolio above it with a mode to follow.",
            ManagedAs.PersonalIndex when plan.Companies is not (>= 0 and <= MaximumCompanies) => $"A personal index holds from 0 to {MaximumCompanies} companies.",
            _ => null,
        };
    }

    /// <summary>
    /// The rows that save a plan, in one batch: the portfolio's new model and its lines or index, then the portfolio pointing
    /// at it; or the portfolio pointing at none (Manual, or as the portfolio above it).  A personal index that stays one and
    /// changes only its companies has its index row changed in place.  Empty when nothing changes.
    /// </summary>
    /// <param name="plan">The mode chosen.</param>
    /// <param name="context">The portfolio, as it is.</param>
    /// <param name="added">The securities added on the page: lines with no weight, for target weights.</param>
    /// <param name="removed">The holdings removed on the page, by their key on the page: lines of zero, for target weights.</param>
    /// <param name="newKey">Makes a new key.</param>
    /// <param name="weights">The weights set on the page, by the line's key on the page, as fractions: for target weights.</param>
    public static IReadOnlyList<LedgerScriptOperation> Build(
        ManagementPlan plan,
        ManagementContext context,
        IEnumerable<SecurityChoice> added,
        IEnumerable<string> removed,
        Func<Guid> newKey,
        IReadOnlyDictionary<string, decimal>? weights = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problem(plan, context.Parent) is { } problem)
        {
            throw new ArgumentException(problem, nameof(plan));
        }

        var current = Current(context);
        var rows = new List<LedgerScriptOperation>();
        switch (plan.Mode)
        {
            case ManagedAs.AsParent:
                if (current != plan.Mode)
                {
                    rows.Add(PointAt(context.Portfolio, null));
                }

                break;

            case ManagedAs.Manual when context is { OwnsModel: true, Governing.ModelKind: ModelKind.Manual }:
                throw new ArgumentException("It is already managed by hand: commit its lines instead.", nameof(plan));

            case ManagedAs.Manual:
                {
                    // A Manual model of its own, so how it is managed is stated (founder, December 15).  What it holds, and what was
                    // added on the page, are lines with no weight: never traded.  What was removed on the page is simply left out.
                    var model = NewModel(context, ModelKind.Manual, newKey);
                    rows.Add(NewPortfolios.InsertRow("Model", model));
                    var gone = removed.ToHashSet(StringComparer.Ordinal);
                    var kept = context.Holdings.Where(holding => !gone.Contains(Workspace.KeyOf(holding))).Concat(added);
                    var empty = new ModelView(model.Name, ModelKind.Manual, model.CashRule, null, null, [], false, model.ModelId);
                    rows.AddRange(ModelChanges.Build(empty, kept, [], context.Listings, newKey));
                    rows.Add(PointAt(context.Portfolio, model.ModelId));
                    break;
                }

            case ManagedAs.PersonalIndex when current == ManagedAs.PersonalIndex:
                // Its companies, its ranking and its volatility target are on its index row (model 1.2): one update.  The reserve asset is the
                // portfolio's, set in its settings.
                if (context.OwnIndex is { } index)
                {
                    var changed = new IndexModelDto
                    {
                        ModelId = index.ModelId,
                        Companies = plan.Companies!.Value,
                        IndexCode = plan.IndexCode ?? index.IndexCode,
                        VolatilityTarget = plan.Risk is { } risk ? risk.VolatilityTarget ?? 0m : index.VolatilityTarget,
                        RowVersion = index.RowVersion,
                    };
                    if (changed.Companies != index.Companies || changed.VolatilityTarget != index.VolatilityTarget || changed.IndexCode != index.IndexCode)
                    {
                        rows.Add(NewPortfolios.UpdateRow("IndexModel", new { index.ModelId }, changed));
                    }
                }

                break;

            case ManagedAs.PersonalIndex:
                {
                    // A new personal index starts at the dial's setting (0% unless turned: all in the reserve, founder, December 6).
                    // Its reserve is the portfolio's (none: the broker's cash, founder, December 8).
                    var model = NewModel(context, ModelKind.ConstantWeightIndex, newKey);
                    rows.Add(NewPortfolios.InsertRow("Model", model));
                    rows.Add(NewPortfolios.InsertRow("IndexModel", new IndexModelDto
                    {
                        ModelId = model.ModelId,
                        Companies = plan.Companies!.Value,
                        IndexCode = plan.IndexCode ?? IndexCode,
                        VolatilityTarget = plan.Risk?.VolatilityTarget ?? 0m,
                    }));
                    rows.Add(PointAt(context.Portfolio, model.ModelId));
                    break;
                }

            case ManagedAs.TargetWeights when current == ManagedAs.TargetWeights:
                throw new ArgumentException("It is already managed by target weights: commit its lines instead.", nameof(plan));

            case ManagedAs.TargetWeights:
                {
                    // Everything it holds comes in at the weight set on the page (founder, December 24), or with none, so it isn't
                    // bought or sold until the person gives it one; what was removed on the page is a zero (sold).  Fully invested:
                    // only a personal index has a volatility target.
                    var model = NewModel(context, ModelKind.FixedWeights, newKey);
                    rows.Add(NewPortfolios.InsertRow("Model", model));
                    var gone = removed.ToHashSet(StringComparer.Ordinal);
                    var kept = context.Holdings.Where(holding => !gone.Contains(Workspace.KeyOf(holding))).Concat(added);
                    var empty = new ModelView(model.Name, ModelKind.FixedWeights, model.CashRule, null, null, [], false, model.ModelId);
                    rows.AddRange(ModelChanges.Build(empty, kept, gone, context.Listings, newKey, weights));
                    rows.Add(PointAt(context.Portfolio, model.ModelId));
                    break;
                }
        }

        return rows;
    }

    /// <summary>The mode the portfolio is in now.</summary>
    private static ManagedAs Current(ManagementContext context) => context switch
    {
        { Governing: null } => ManagedAs.Manual,
        { OwnsModel: false } => ManagedAs.AsParent,
        { Governing.ModelKind: ModelKind.Manual } => ManagedAs.Manual,
        { Governing.ModelKind: ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex } => ManagedAs.PersonalIndex,
        _ => ManagedAs.TargetWeights,
    };

    /// <summary>A new model of its own, named for the portfolio: fully invested, or keeping a fixed amount of cash if the model
    /// that governs it now keeps one.  The thermostat's setting is on a personal index's own row, not here.  A personal
    /// index's band is pre-registration §20's 0.5%, whatever the old model's (founder, December 9: what is shown is what was
    /// tested).  A Manual model has no band, as it never trades, so target weights chosen after one start at the usual band, not
    /// at none, which would trade every drift (founder, December 24).</summary>
    private static ModelDto NewModel(ManagementContext context, ModelKind kind, Func<Guid> newKey) => new()
    {
        ModelId = newKey(),
        Name = context.Name.Length > 64 ? context.Name[..64] : context.Name,
        ModelKind = kind,
        CashRule = context.Governing?.CashRule ?? CashRule.None,
        CashAmount = context.Governing?.CashAmount,
        Band = (kind, context.Governing) switch
        {
            (ModelKind.Manual, _) => 0m,
            (ModelKind.FixedWeights, { ModelKind: not ModelKind.Manual } governing) => governing.Band,
            _ => NewPortfolios.Band,
        },
    };

    private static LedgerScriptOperation PointAt(PortfolioDto portfolio, Guid? modelId) =>
        NewPortfolios.UpdateRow("Portfolio", new { portfolio.PortfolioId }, new PortfolioDto
        {
            PortfolioId = portfolio.PortfolioId,
            ModelId = modelId,
            BaseCurrency = portfolio.BaseCurrency,
            PrimaryAccountId = portfolio.PrimaryAccountId,
            ReserveAssetId = portfolio.ReserveAssetId,
            RowVersion = portfolio.RowVersion,
        });
}
