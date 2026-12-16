// <copyright file="ModelView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>The model that governs a portfolio, as the "Managed as" pane shows it.</summary>
/// <param name="Kind">What it holds: fixed weights, an index of the largest companies, or a list.</param>
/// <param name="CashRule">How much of it is cash: none, or a fixed amount.</param>
/// <param name="VolatilityTarget">A personal index's volatility target, a fraction a year (0 holds everything in its reserve
/// asset); null for the other models, which have none (founder, December 6, 2026).</param>
/// <param name="Companies">How many companies an index model holds.</param>
/// <param name="Lines">Its fixed weights, largest first.</param>
/// <param name="IsInherited">Whether it is a parent portfolio's.</param>
/// <param name="ModelId">The model.</param>
/// <param name="Thermostats">Its thermostat in each currency, as the ledger last measured it (a personal index only).</param>
/// <param name="Reserve">A personal index's reserve asset: what it holds whatever it doesn't put in stocks; null for the other models.</param>
/// <param name="Band">How far a holding may be off its weight, a fraction of the pool, before the run trades it.</param>
/// <param name="RebalanceDay">The close at which the ledger trades every holding to its weight, whatever the band; null for none.</param>
public sealed record ModelView(string Name, ModelKind Kind, CashRule CashRule, decimal? VolatilityTarget, int? Companies, IReadOnlyList<ModelLineView> Lines, bool IsInherited, Guid ModelId = default, IReadOnlyList<ThermostatView>? Thermostats = null, ReserveChoice? Reserve = null, decimal Band = 0m, DateOnly? RebalanceDay = null, string? IndexCode = null)
{
    /// <summary>
    /// Gets a value indicating whether whether Commit Changes can save what the page adds and removes: the portfolio's own model of fixed weights.  A parent's
    /// model is changed on the parent's page; a personal index's companies come from its ranking (a company is restricted, not
    /// removed).
    /// </summary>
    public bool TakesLines => !this.IsInherited && this.Kind is ModelKind.FixedWeights or ModelKind.Manual;

    /// <summary>Gets a value indicating whether weights can be typed for its lines: its own model of target weights (not Manual).</summary>
    public bool TakesWeights => !this.IsInherited && this.Kind == ModelKind.FixedWeights;

    /// <summary>Gets a value indicating whether it has a thermostat: a personal index, the only model with one.</summary>
    public bool HasThermostat => this.Kind is ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex;

    /// <summary>The share its weights apply to in a currency: a personal index's thermostat's share in stocks, or all of it.</summary>
    public decimal? ShareIn(string currency) =>
        !this.HasThermostat ? 1m : (this.Thermostats ?? []).FirstOrDefault(thermostat => thermostat.Currency == currency)?.InvestedShare;
}
