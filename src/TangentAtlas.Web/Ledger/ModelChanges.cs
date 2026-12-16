// <copyright file="ModelChanges.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// Commit Changes on a portfolio's page (founder, November 27; <c>model-lines-design.md</c>): what the person added and
/// removed there, saved as the model's lines.  A security added is a line with no weight: in the model, held as it is,
/// neither bought nor sold until it is given one.  A holding removed is a line of zero weight: sold at the next rebalance.
/// Re-adding a line removed before takes its zero away again.  A weight typed on the page (founder, December 2: target
/// weights seek the weights given in the model) is the line's fraction: of the whole portfolio, or with a volatility target
/// of the share it invests.  A security the household has no listing of yet in the
/// portfolio's currency gets one (its node, asset and ticker), as a new portfolio's do.
/// </summary>
public static class ModelChanges
{
    /// <summary>What is wrong with committing to a model, in the person's words; null when it can be committed.</summary>
    public static string? Problem(ModelView? model) => model switch
    {
        null => "This portfolio has no model of its own yet: what it holds is tracked, not managed.",
        { IsInherited: true } => $"Its model, {model.Name}, belongs to a portfolio above it: change it there.",
        { Kind: not (ModelKind.FixedWeights or ModelKind.Manual) } => "A personal index's companies come from its ranking: restrict a company to keep it out.",
        _ => null,
    };

    /// <summary>
    /// The rows that save the page's changes to the model, in one batch.
    /// </summary>
    /// <param name="model">The portfolio's own model of fixed weights.</param>
    /// <param name="added">The securities added on the page.</param>
    /// <param name="removed">The holdings removed on the page, by their key on the page (<see cref="Workspace.KeyOf(string, string)"/>).</param>
    /// <param name="listings">The household's listings: each security's key on the page (currency and ticker) to its asset.</param>
    /// <param name="newKey">Makes a new key.</param>
    /// <param name="weights">The weights typed on the page, by the line's key on the page, as fractions (0.15 for 15%).</param>
    /// <returns>The rows; empty when nothing changes.</returns>
    public static IReadOnlyList<LedgerScriptOperation> Build(
        ModelView model,
        IEnumerable<SecurityChoice> added,
        IEnumerable<string> removed,
        IReadOnlyDictionary<string, Guid> listings,
        Func<Guid> newKey,
        IReadOnlyDictionary<string, decimal>? weights = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(listings);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problem(model) is { } problem)
        {
            throw new ArgumentException(problem, nameof(model));
        }

        var rows = new List<LedgerScriptOperation>();
        var lines = model.Lines.ToDictionary(Workspace.KeyOf, StringComparer.Ordinal);
        var created = new Dictionary<string, Guid>(StringComparer.Ordinal);

        void Write(ModelLineView? line, Guid assetId, decimal? fraction)
        {
            var row = new WeightDto { ModelId = model.ModelId, AssetId = assetId, Fraction = fraction, RowVersion = line?.RowVersion ?? 0 };
            rows.Add(line is null ? NewPortfolios.InsertRow("Weight", row) : NewPortfolios.UpdateRow("Weight", new { row.ModelId, row.AssetId }, row));
        }

        var gone = removed.ToHashSet(StringComparer.Ordinal);
        var manual = model.Kind == ModelKind.Manual;
        foreach (var key in gone)
        {
            if (manual || key.StartsWith(Workspace.CashKeyOf(string.Empty), StringComparison.Ordinal))
            {
                // Nothing is sold (a Manual model is never traded, and a currency is what trades leave): the line is deleted (founder, December 15).
                if (lines.TryGetValue(key, out var placeholder))
                {
                    rows.Add(NewPortfolios.DeleteRow("Weight", new { model.ModelId, placeholder.AssetId }, placeholder.RowVersion));
                }
            }
            else if (lines.TryGetValue(key, out var line))
            {
                if (line.Fraction != 0m)
                {
                    Write(line, line.AssetId, 0m);
                }
            }
            else if (listings.TryGetValue(key, out var assetId))
            {
                Write(null, assetId, 0m);   // held but not in the model: a zero says so, and it is sold
            }
        }

        var typed = manual ? new Dictionary<string, decimal>() : weights ?? new Dictionary<string, decimal>();   // Manual takes no weights
        var done = new HashSet<string>(gone, StringComparer.Ordinal);
        foreach (var choice in added.DistinctBy(Workspace.KeyOf))
        {
            var key = Workspace.KeyOf(choice);
            decimal? weight = typed.TryGetValue(key, out var given) ? given : null;
            done.Add(key);
            if (lines.TryGetValue(key, out var line))
            {
                if (line.Fraction == 0m || (weight is not null && line.Fraction != weight))
                {
                    Write(line, line.AssetId, weight);   // removed before: back in the model, held as it is unless weighted
                }

                continue;
            }

            if (choice.Class == AssetClass.Cash)
            {
                // A currency is the same security everywhere, under its fixed ID: never made here.
                Write(null, listings.TryGetValue(key, out var held) ? held : CurrencyAssets.IdOf(choice.Currency) ?? throw new ArgumentException($"{choice.Currency} isn't a currency the ledger knows.", nameof(added)), null);
                continue;
            }

            if (!listings.TryGetValue(key, out var assetId) && !created.TryGetValue(key, out assetId))
            {
                var kind = choice.Class == AssetClass.Funds ? AssetType.Fund : AssetType.Equity;
                assetId = NewPortfolios.AddAsset(rows, NewPortfolios.Normalize(choice.Symbol), kind, newKey, choice.Currency).AssetId;
                created[key] = assetId;
            }

            Write(null, assetId, weight);
        }

        // A weight typed for a line already in the model, or for a holding the model doesn't name yet.
        foreach (var (key, weight) in typed.Where(pair => !done.Contains(pair.Key)).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (lines.TryGetValue(key, out var line))
            {
                if (line.Fraction != weight)
                {
                    Write(line, line.AssetId, weight);
                }
            }
            else if (listings.TryGetValue(key, out var assetId))
            {
                Write(null, assetId, weight);
            }
        }

        return rows;
    }

    /// <summary>The household's listings by their key on the page: each ticker in each currency, and each currency, to its asset.</summary>
    public static IReadOnlyDictionary<string, Guid> ListingsOf(AtlasLedger.Model.Replica.LedgerPartition partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        var listings = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var symbol in partition.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Ticker && !string.IsNullOrEmpty(symbol.Currency)))
        {
            if (partition.FindAsset(symbol.NodeId) is { AssetType: not AssetType.Cash })
            {
                listings.TryAdd(Workspace.KeyOf(symbol.Code.ToUpperInvariant(), symbol.Currency!), symbol.NodeId);
            }
        }

        foreach (var symbol in partition.Symbols.Where(symbol => symbol.Scheme == SymbolScheme.Currency))
        {
            if (partition.FindAsset(symbol.NodeId) is { AssetType: AssetType.Cash } cash)
            {
                listings.TryAdd(Workspace.CashKeyOf(cash.QuoteCurrency), cash.AssetId);
            }
        }

        return listings;
    }
}
