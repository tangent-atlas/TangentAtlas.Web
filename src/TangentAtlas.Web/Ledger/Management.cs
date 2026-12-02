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
    /// <summary>The index a personal index follows: the TA500 rules (US head office, no depositary receipts, 12 months of trading, NYSE and Nasdaq).</summary>
    public const string IndexCode = "TA500";

    /// <summary>A new personal index's companies, until the person chooses (the Joe 10's).</summary>
    public const int DefaultCompanies = 10;

    /// <summary>The most companies a personal index can hold: the whole index.</summary>
    public const int MaximumCompanies = 500;

    /// <summary>Gets the three modes, in the order the drop-down lists them.</summary>
    public static IReadOnlyList<ManagedAs> Modes { get; } = [ManagedAs.Manual, ManagedAs.TargetWeights, ManagedAs.PersonalIndex];

    /// <summary>A mode's name, as the drop-down and the status line say it.</summary>
    public static string Label(ManagedAs mode, string? parent = null) => mode switch
    {
        ManagedAs.Manual => "Manual",
        ManagedAs.TargetWeights => "Target weights",
        ManagedAs.PersonalIndex => "Personal index",
        _ => parent is null ? "As the portfolio above it" : $"As {parent}",
    };

    /// <summary>The mode a portfolio is in now, from the model that governs it.</summary>
    public static ManagedAs Of(ModelView? model) => model switch
    {
        null => ManagedAs.Manual,
        { IsInherited: true } => ManagedAs.AsParent,
        { Kind: ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex } => ManagedAs.PersonalIndex,
        _ => ManagedAs.TargetWeights,
    };

    /// <summary>Whether a mode takes the holdings the person adds and removes on the page.</summary>
    public static bool TakesLines(ManagedAs mode) => mode == ManagedAs.TargetWeights;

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
    public static IReadOnlyList<LedgerScriptOperation> Build(
        ManagementPlan plan,
        ManagementContext context,
        IEnumerable<SecurityChoice> added,
        IEnumerable<string> removed,
        Func<Guid> newKey)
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
            case ManagedAs.Manual or ManagedAs.AsParent:
                if (current != plan.Mode)
                {
                    rows.Add(PointAt(context.Portfolio, null));
                }

                break;

            case ManagedAs.PersonalIndex when current == ManagedAs.PersonalIndex:
                if (context.OwnIndex is { } index && index.Companies != plan.Companies)
                {
                    rows.Add(NewPortfolios.UpdateRow("IndexModel", new { index.ModelId }, new IndexModelDto { ModelId = index.ModelId, Companies = plan.Companies!.Value, IndexCode = index.IndexCode, RowVersion = index.RowVersion }));
                }

                rows.AddRange(RiskRows(context, plan.Risk));
                break;

            case ManagedAs.PersonalIndex:
                {
                    var model = NewModel(context, ModelKind.ConstantWeightIndex, newKey, plan.Risk);
                    rows.Add(NewPortfolios.InsertRow("Model", model));
                    rows.Add(NewPortfolios.InsertRow("IndexModel", new IndexModelDto { ModelId = model.ModelId, Companies = plan.Companies!.Value, IndexCode = IndexCode }));
                    rows.Add(PointAt(context.Portfolio, model.ModelId));
                    break;
                }

            case ManagedAs.TargetWeights when current == ManagedAs.TargetWeights:
                if (plan.Risk is null)
                {
                    throw new ArgumentException("It is already managed by target weights: commit its lines instead.", nameof(plan));
                }

                rows.AddRange(RiskRows(context, plan.Risk));
                break;

            case ManagedAs.TargetWeights:
                {
                    // Everything it holds comes in with no weight, so nothing is bought or sold until the person gives weights;
                    // what was removed on the page is a zero (sold), what was added a line with no weight.
                    var model = NewModel(context, ModelKind.FixedWeights, newKey, plan.Risk);
                    rows.Add(NewPortfolios.InsertRow("Model", model));
                    var gone = removed.ToHashSet(StringComparer.Ordinal);
                    var kept = context.Holdings.Where(holding => !gone.Contains(Workspace.KeyOf(holding.Symbol, holding.Currency))).Concat(added);
                    var empty = new ModelView(model.Name, ModelKind.FixedWeights, model.CashRule, model.VolatilityTarget, null, [], false, model.ModelId);
                    rows.AddRange(ModelChanges.Build(empty, kept, gone, context.Listings, newKey));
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
        { Governing.ModelKind: ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex } => ManagedAs.PersonalIndex,
        _ => ManagedAs.TargetWeights,
    };

    /// <summary>A new model of its own, named for the portfolio, keeping the risk setting that governs it now (none if none does).</summary>
    /// <summary>The risk dial's row: the portfolio's own model with the new target, when the dial was turned to a new one.</summary>
    private static IEnumerable<LedgerScriptOperation> RiskRows(ManagementContext context, RiskChange? risk)
    {
        if (risk is null || !context.OwnsModel || context.Governing is not { } model)
        {
            yield break;
        }

        var changed = WithRisk(model, risk);
        if (changed.CashRule != model.CashRule || changed.VolatilityTarget != model.VolatilityTarget)
        {
            yield return NewPortfolios.UpdateRow("Model", new { model.ModelId }, changed);
        }
    }

    /// <summary>
    /// A model with the risk dial's setting: a volatility target (its window kept, or the thermostat's 21 days), or fully
    /// invested; the rest as it was.
    /// </summary>
    private static ModelDto WithRisk(ModelDto model, RiskChange? risk)
    {
        if (risk is null)
        {
            return model;
        }

        return new ModelDto
        {
            ModelId = model.ModelId,
            Name = model.Name,
            ModelKind = model.ModelKind,
            CashRule = risk.VolatilityTarget is not null ? CashRule.VolatilityTarget : model.CashRule == CashRule.VolatilityTarget ? CashRule.None : model.CashRule,
            CashAmount = model.CashAmount,
            VolatilityTarget = risk.VolatilityTarget,
            VolatilityWindow = risk.VolatilityTarget is null ? model.VolatilityWindow : (model.VolatilityWindow ?? NewPortfolios.VolatilityWindow),
            VolatilityBand = model.VolatilityBand,
            Band = model.Band,
            RowVersion = model.RowVersion,
        };
    }

    private static ModelDto NewModel(ManagementContext context, ModelKind kind, Func<Guid> newKey, RiskChange? change)
    {
        var risk = context.Governing is { } governing ? WithRisk(governing, change) : change is null ? null : WithRisk(new ModelDto { Band = NewPortfolios.Band }, change);
        return new ModelDto
        {
            ModelId = newKey(),
            Name = context.Name.Length > 64 ? context.Name[..64] : context.Name,
            ModelKind = kind,
            CashRule = risk?.CashRule ?? CashRule.None,
            CashAmount = risk?.CashAmount,
            VolatilityTarget = risk?.VolatilityTarget,
            VolatilityWindow = risk?.VolatilityWindow,
            VolatilityBand = risk?.VolatilityBand,
            Band = risk?.Band ?? NewPortfolios.Band,
        };
    }

    private static LedgerScriptOperation PointAt(PortfolioDto portfolio, Guid? modelId) =>
        NewPortfolios.UpdateRow("Portfolio", new { portfolio.PortfolioId }, new PortfolioDto
        {
            PortfolioId = portfolio.PortfolioId,
            ModelId = modelId,
            BaseCurrency = portfolio.BaseCurrency,
            PrimaryAccountId = portfolio.PrimaryAccountId,
            RowVersion = portfolio.RowVersion,
        });
}
