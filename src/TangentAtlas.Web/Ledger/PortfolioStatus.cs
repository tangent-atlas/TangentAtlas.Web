using System.Globalization;
using AtlasLedger.Model;

namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A portfolio's status in plain words (founder, November 28: "simple, to the point, only necessary information"): what its
/// model does, and what the person has restricted.  It doesn't repeat what the card already shows (the name, the cash in the bar, the figures)
/// and gives no measure of its own: a second volatility beside the card's would read as a second answer (founder, November
/// 28 late night).  Written from fixed sentences filled in with the ledger's facts, not by a model, so every sentence it
/// can ever say is in this file for counsel to read: each states what is true now about the person's own settings; none
/// says what will happen (<c>household-product.md</c> §7), and none proposes a setting.
/// </summary>
public static class PortfolioStatus
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>The portfolio's status: one or two short sentences, or null when there is nothing to say.</summary>
    public static string? Of(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        var model = portfolio.Model;
        if (model is null)
        {
            return null;
        }

        var why = Why(portfolio, model);
        var restricted = Restricted(portfolio, model);
        return why is null ? restricted : restricted is null ? why : $"{why} {restricted}";
    }

    /// <summary>
    /// What its model does, in the model's own terms (founder: "a constant weight, constant volatility model that targets a
    /// 15% volatility"), and, until it can, that it is still gathering the prices to measure.
    /// </summary>
    private static string? Why(PortfolioView portfolio, ModelView model)
    {
        if (model.Kind != ModelKind.FixedWeights)
        {
            return null;
        }

        if (model.CashRule != CashRule.VolatilityTarget || model.VolatilityTarget is not { } target)
        {
            return "Constant weights.";
        }

        var thermostat = (model.Thermostats ?? []).FirstOrDefault(item => item.Currency == portfolio.Currency) ?? (model.Thermostats ?? []).FirstOrDefault();
        return $"Constant weights, targeting {Percent(target)} volatility." + (thermostat is { InvestedShare: not null } ? "" : " Gathering a month of prices to measure it.");
    }

    /// <summary>The companies the person has restricted among its own: named when one or two, counted beyond.</summary>
    private static string? Restricted(PortfolioView portfolio, ModelView model)
    {
        var restricted = (portfolio.Restrictions ?? [])
            .Where(restriction => restriction.Scheme == SymbolScheme.Ticker)
            .Select(restriction => restriction.Code.ToUpperInvariant())
            .Where(code => model.Lines.Any(line => line.Symbol.Equals(code, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return restricted.Length switch
        {
            0 => null,
            1 => $"{restricted[0]} is restricted.",
            2 => $"{restricted[0]} and {restricted[1]} are restricted.",
            _ => $"{restricted.Length} companies are restricted.",
        };
    }

    private static string Percent(decimal fraction) => Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", English) + "%";
}
