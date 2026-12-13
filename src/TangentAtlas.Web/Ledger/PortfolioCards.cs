// <copyright file="PortfolioCards.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;

/// <summary>
/// The dashboard's portfolio cards, in the layout of Ken's portfolios on Your plan: the holdings bar, then the row of figures
/// (return, volatility, Sharpe ratio, worst drop, and what the money put in grew to).
/// </summary>
/// <remarks>
/// The bar's widths are always true to the money.  Each holding of at least <see cref="OwnSegment"/> of the portfolio is a
/// segment of its own; the smaller ones are one "N more" segment, divided into one part per holding; cash is last.  Which
/// labels show is the browser's to decide, by what fits (app.css, <c>.ta-holdings-fit</c>): the ticker and amount, the
/// ticker alone, or nothing; a label is never cut off, and hovering shows each holding in full.
/// </remarks>
public static class PortfolioCards
{
    /// <summary>The share of the portfolio that earns a holding a segment of its own on the bar.</summary>
    public const decimal OwnSegment = 0.04m;

    /// <summary>The market days the card's volatility looks back over: the thermostat's own window.</summary>
    public const int VolatilityDays = 21;

    private static readonly string[] Colours = ["ta-holdings-c1", "ta-holdings-c3", "ta-holdings-c2", "ta-holdings-c4"];

    /// <summary>The bar of a portfolio's holdings; empty while nothing is valued.</summary>
    public static IReadOnlyList<HoldingsSegment> Bar(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        if (portfolio.MarketValue is not > 0m || portfolio.Holdings.Any(holding => holding.MarketValue is null))
        {
            return [];
        }

        var total = portfolio.MarketValue.Value;
        var currency = portfolio.Currency;
        var invested = portfolio.Holdings
            .Where(holding => !holding.IsCash && holding.MarketValue > 0m)
            .OrderByDescending(holding => holding.MarketValue)
            .ThenBy(holding => holding.Symbol, StringComparer.Ordinal)
            .ToArray();
        var cash = portfolio.Holdings.Where(holding => holding.IsCash).Sum(holding => holding.MarketValue!.Value);
        string Line(HoldingView holding) => $"{holding.Symbol} {Currencies.Format(holding.MarketValue, currency)}";
        var segments = invested
            .Where(holding => holding.MarketValue!.Value / total >= OwnSegment)
            .Select((holding, index) => Segment(holding.Symbol, holding.MarketValue!.Value, total, Colours[index % Colours.Length], currency, Line(holding), []))
            .ToList();
        var rest = invested.Where(holding => holding.MarketValue!.Value / total < OwnSegment).ToArray();
        if (rest.Length > 0)
        {
            var restValue = rest.Sum(holding => holding.MarketValue!.Value);
            segments.Add(Segment(
                $"{rest.Length} more",
                restValue,
                total,
                "ta-holdings-group",
                currency,
                string.Join("\n", rest.Select(Line)),
                [.. rest.Select(holding => Math.Round(holding.MarketValue!.Value / restValue * 100m, 2))]));
        }

        if (cash > 0m)
        {
            segments.Add(Segment("Cash", cash, total, "ta-holdings-cash", currency, $"Cash {Currencies.Format(cash, currency)}", []));
        }

        return segments;
    }

    /// <summary>
    /// The bar of a portfolio's asset classes (founder, November 27): the dashboard's summary, one segment per class it holds
    /// (stocks, funds, bonds and so on, then cash), each with its share in whole percent.  The widths are true to the money;
    /// what is owed takes its share by size, as weights do.  Empty while anything is unvalued.
    /// </summary>
    public static IReadOnlyList<HoldingsSegment> Classes(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        if (portfolio.Holdings.Count == 0 || portfolio.Holdings.Any(holding => holding.MarketValue is null))
        {
            return [];
        }

        var byClass = portfolio.Holdings
            .GroupBy(holding => holding.Class)
            .ToDictionary(group => group.Key, group => (Gross: group.Sum(holding => Math.Abs(holding.MarketValue!.Value)), Net: group.Sum(holding => holding.MarketValue!.Value), Holdings: group.ToArray()));
        var total = byClass.Values.Sum(item => item.Gross);
        if (total <= 0m)
        {
            return [];
        }

        var english = CultureInfo.GetCultureInfo("en-US");
        return
        [
            .. AssetClasses.BarOrder
                .Where(assetClass => byClass.TryGetValue(assetClass, out var item) && item.Gross > 0m)
                .Select(assetClass =>
                {
                    var item = byClass[assetClass];
                    var share = item.Gross / total;
                    var label = AssetClasses.Label(assetClass);
                    return new HoldingsSegment(
                        label,
                        Math.Round(share * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", english) + "%",
                        Math.Round(share * 100m, 2),
                        AssetClasses.CssClass(assetClass),
                        $"{label} {Currencies.Format(item.Net, portfolio.Currency)}",
                        []);
                }),
        ];
    }

    /// <summary>
    /// The stocks' share of a portfolio for its temperature bar (founder, December 6), in whole percent: everything but cash
    /// (the reserve), as a share of its gross value; null while anything is unvalued or nothing is held.
    /// </summary>
    public static int? StockPercent(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        if (portfolio.Holdings.Count == 0 || portfolio.Holdings.Any(holding => holding.MarketValue is null))
        {
            return null;
        }

        var gross = portfolio.Holdings.Sum(holding => Math.Abs(holding.MarketValue!.Value));
        if (gross <= 0m)
        {
            return null;
        }

        var cash = portfolio.Holdings.Where(holding => holding.Class == AssetClass.Cash).Sum(holding => Math.Abs(holding.MarketValue!.Value));
        return Math.Clamp((int)Math.Round((1m - (cash / gross)) * 100m, 0, MidpointRounding.AwayFromZero), 0, 100);
    }

    /// <summary>A share invested (one is fully invested) in whole percent for a temperature bar; null when there is none.</summary>
    public static int? InvestedPercent(decimal? share) =>
        share is { } value ? Math.Clamp((int)Math.Round(value * 100m, 0, MidpointRounding.AwayFromZero), 0, 100) : null;

    /// <summary>The bar in words, for a screen reader.</summary>
    public static string Describe(PortfolioView portfolio, IReadOnlyList<HoldingsSegment> bar) =>
        $"{portfolio.Name}: " + string.Join(", ", bar.Select(segment => $"{segment.Label} {segment.Amount}"));

    /// <summary>
    /// The row of figures.  Returns are annualized only over a year or more (252 market days); before that the card shows
    /// the return since it started, labelled "Return".
    /// </summary>
    public static IReadOnlyList<CardFigure> Figures(PortfolioView portfolio)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        return Figures(portfolio.Performance, portfolio.Days, portfolio.NetFlows, portfolio.MarketValue, portfolio.Currency);
    }

    /// <summary>An account's row of figures, as a portfolio's: its card on the dashboard (founder, November 28).</summary>
    public static IReadOnlyList<CardFigure> Figures(AccountView account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Figures(account.Performance, account.Days, account.NetContributions, account.MarketValue, account.Currency);
    }

    /// <summary>
    /// The card's volatility (founder, November 28): the trailing 21 days, the window the thermostat targets, so the figure
    /// sits beside the setting it answers to; with fewer days, whatever there are (a standard deviation needs two).  The
    /// annualized sample standard deviation of the daily returns, as <c>Performance.Measure</c> computes it.
    /// </summary>
    public static decimal? TrailingVolatility(IReadOnlyList<DayView> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var returns = days.Where(day => day.Return is not null).TakeLast(VolatilityDays).Select(day => (double)day.Return!.Value).ToArray();
        if (returns.Length < 2)
        {
            return null;
        }

        var mean = returns.Average();
        var deviation = Math.Sqrt(returns.Sum(value => (value - mean) * (value - mean)) / (returns.Length - 1)) * Math.Sqrt(252d);
        return double.IsFinite(deviation) ? Math.Round((decimal)deviation, 6) : null;
    }

    /// <summary>
    /// When the figures are measured from, for the caption; null before the first measured close (the figures' dashes say
    /// so already).
    /// </summary>
    public static string? Since(PortfolioView portfolio) =>
        portfolio.Performance?.From is { } from ? $"Since {from.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"))}" : null;

    /// <summary>A dollar amount, short: $830k, $1,054k; under $10,000 in full.</summary>
    public static string Abbreviate(decimal? value) => Currencies.Abbreviate(value, Currencies.Dollar);

    private static IReadOnlyList<CardFigure> Figures(PerformanceView? performance, IReadOnlyList<DayView> days, decimal netFlows, decimal? marketValue, string currency)
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        string Percent(decimal? value, string format = "P1") => value is { } number ? number.ToString(format, english) : "—";
        var yearOrMore = performance is { Returns: >= 252 };
        return
        [
            yearOrMore ? new CardFigure("Annual return", Percent(performance!.AnnualizedReturn)) : new CardFigure("Return", Percent(performance?.TotalReturn)),
            new CardFigure("Volatility", Percent(TrailingVolatility(days))),
            new CardFigure("Sharpe ratio", performance?.SharpeRatio is { } sharpe ? sharpe.ToString("0.00", english) : "—"),
            new CardFigure("Worst drop", performance?.MaximumDrawdown is { } drop ? (drop == 0m ? "0%" : "−" + drop.ToString("P1", english)) : "—"),
            new CardFigure($"{Currencies.Abbreviate(netFlows, currency)} grew to", Currencies.Abbreviate(marketValue, currency)),
        ];
    }

    private static HoldingsSegment Segment(string label, decimal value, decimal total, string css, string currency, string title, IReadOnlyList<decimal> parts) =>
        new(label, Currencies.Abbreviate(value, currency), Math.Round(value / total * 100m, 2), css, title, parts);
}
