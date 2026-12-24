// <copyright file="PortfolioDraft.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A portfolio page's uncommitted changes: the mode chosen, a personal index's companies and risk, the securities added,
/// the holdings removed, the weights set, and what a personal index is ranked by.
/// </summary>
public sealed record PortfolioDraft(
    ManagedAs? Mode,
    int? Companies,
    decimal? Risk,
    IReadOnlyList<SecurityChoice> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyDictionary<string, decimal> Weights,
    string? IndexCode = null)
{
    /// <summary>Gets a value indicating whether nothing was changed.</summary>
    public bool IsEmpty => this.Mode is null && this.Companies is null && this.Risk is null && this.Added.Count == 0 && this.Removed.Count == 0 && this.Weights.Count == 0 && this.IndexCode is null;

    /// <summary>A typed percent as the share of the portfolio kept: to the hundredth of a percent.</summary>
    public static decimal FractionOf(decimal percent) => Math.Round(Math.Clamp(percent, 0m, 100m), 2) / 100m;

    /// <summary>Whether weights can be set: under target weights, the portfolio's own model of them or one newly chosen, whose weights are committed with it.</summary>
    public bool TakesWeights(ModelView? model) =>
        (this.Mode ?? Management.Of(model)) == ManagedAs.TargetWeights && (this.Mode is not null || model is { TakesWeights: true });

    /// <summary>A holding's weight as changed, else its model's; null for none.  Target weights newly chosen start with none.</summary>
    public decimal? WeightOf(ModelView? model, string key) => this.Weights.TryGetValue(key, out var set) ? set : this.ModelWeightOf(model, key);

    /// <summary>Every line with a weight, by its key: the model's, then those set here alone, less what is removed and cash.</summary>
    public IEnumerable<(string Key, decimal Fraction)> Weighted(ModelView? model)
    {
        var lines = (this.Mode is not null ? [] : model?.Lines ?? []).Where(line => line.Class != AssetClass.Cash).Select(Workspace.KeyOf).ToArray();
        return lines.Concat(this.Weights.Keys.Except(lines, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            .Where(key => !this.Removed.Contains(key))
            .Select(key => (Key: key, Fraction: this.WeightOf(model, key)))
            .Where(line => line.Fraction is not null)
            .Select(line => (line.Key, line.Fraction!.Value));
    }

    /// <summary>The most a holding can be given: what the other holdings' weights leave of the whole portfolio.</summary>
    public decimal FreeFor(ModelView? model, string key) => Math.Max(0m, 1m - this.Weighted(model).Where(line => line.Key != key).Sum(line => line.Fraction));

    /// <summary>The draft with a holding's weight set, in percent; the model's own weight is no change.</summary>
    public PortfolioDraft WithWeight(ModelView? model, string key, decimal percent)
    {
        var weights = new Dictionary<string, decimal>(this.Weights, StringComparer.Ordinal);
        var fraction = FractionOf(percent);
        if (fraction == this.ModelWeightOf(model, key))
        {
            weights.Remove(key);
        }
        else
        {
            weights[key] = fraction;
        }

        return this with { Weights = weights };
    }

    private decimal? ModelWeightOf(ModelView? model, string key)
    {
        var lines = this.Mode is not null ? [] : model?.Lines ?? [];
        return lines.FirstOrDefault(line => line.Class != AssetClass.Cash && Workspace.KeyOf(line) == key)?.Fraction;
    }
}
