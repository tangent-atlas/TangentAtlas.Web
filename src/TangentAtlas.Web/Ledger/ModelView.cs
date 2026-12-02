// <copyright file="ModelView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>The model that governs a portfolio, as the "Managed as" pane shows it.</summary>
/// <param name="Kind">What it holds: fixed weights, an index of the largest companies, or a list.</param>
/// <param name="CashRule">How much of it is cash: none, a fixed amount, or what a volatility target leaves.</param>
/// <param name="VolatilityTarget">Its volatility target, a fraction a year, under that rule.</param>
/// <param name="Companies">How many companies an index model holds.</param>
/// <param name="Lines">Its fixed weights, largest first.</param>
/// <param name="IsInherited">Whether it is a parent portfolio's.</param>
/// <param name="ModelId">The model.</param>
/// <param name="Thermostats">Its thermostat in each currency, as the ledger last measured it (a volatility target only).</param>
public sealed record ModelView(string Name, ModelKind Kind, CashRule CashRule, decimal? VolatilityTarget, int? Companies, IReadOnlyList<ModelLineView> Lines, bool IsInherited, Guid ModelId = default, IReadOnlyList<ThermostatView>? Thermostats = null)
{
    /// <summary>
    /// Gets a value indicating whether whether Commit Changes can save what the page adds and removes: the portfolio's own model of fixed weights.  A parent's
    /// model is changed on the parent's page; a personal index's companies come from its ranking (a company is restricted, not
    /// removed).
    /// </summary>
    public bool TakesLines => !this.IsInherited && this.Kind == ModelKind.FixedWeights;

    /// <summary>The share its weights apply to in a currency: the thermostat's invested share, or all of it with no target.</summary>
    public decimal? ShareIn(string currency) =>
        this.CashRule != CashRule.VolatilityTarget ? 1m : (this.Thermostats ?? []).FirstOrDefault(thermostat => thermostat.Currency == currency)?.InvestedShare;
}
