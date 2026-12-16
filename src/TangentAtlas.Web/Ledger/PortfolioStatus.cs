// <copyright file="PortfolioStatus.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;
using AtlasLedger.Model;

/// <summary>
/// A portfolio's status in plain words (founder, November 28: "simple, to the point, only necessary information"): how its
/// model is managed and its risk setting.  It doesn't repeat what the card already shows (the name, the cash in the bar,
/// the figures) and gives no measure of its own: a second volatility beside the card's would read as a second answer
/// (founder, November 28 late night).  No details (founder, December 2: what is restricted is a detail, shown on the
/// portfolio's page), and nothing about measuring: the figures use whatever prices there are and settle as days come in
/// (founder, December 2).  Written from fixed sentences filled in with the ledger's facts, not by a model, so every
/// sentence it can ever say is in this file for counsel to read: each states what is true now about the person's own
/// settings; none says what will happen (<c>household-product.md</c> §7), and none proposes a setting.
/// </summary>
public static class PortfolioStatus
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// The portfolio's status: how it is managed, by the mode's name (founder, November 29: Target weights or Personal
    /// index), with its risk setting when it has one; null when there is nothing to say (Manual has no model).
    /// </summary>
    public static string? Of(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        if (portfolio.Model is not { } model)
        {
            return null;
        }

        var mode = model.Kind switch
        {
            ModelKind.FixedWeights => "Target weights",
            ModelKind.ConstantWeightIndex or ModelKind.IndexWeightIndex when model.Companies is { } companies =>
                $"Personal index of {companies.ToString("N0", English)} {(companies == 1 ? "company" : "companies")}{RankedBy(model.IndexCode)}",
            _ => null,
        };
        if (mode is null)
        {
            return null;
        }

        return model.HasThermostat && model.VolatilityTarget is { } target
            ? $"{mode}, with a {Percent(target)} volatility target."
            : mode + ".";
    }

    /// <summary>The ranking, said only when it isn't market value (founder, December 15: by market value, nothing changes).</summary>
    private static string RankedBy(string? indexCode) =>
        indexCode is null || string.Equals(indexCode, Management.IndexCode, StringComparison.OrdinalIgnoreCase) ? string.Empty : $" ranked by {Management.RankingLabel(indexCode).ToLowerInvariant()}";

    private static string Percent(decimal fraction) => Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", English) + "%";
}
