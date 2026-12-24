// <copyright file="ConciergeSituation.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

using System.Globalization;
using System.Text;
using TangentAtlas.Web.Ledger;

/// <summary>
/// What the concierge is told with each message: the page the person is on, and their portfolios' names, worth and
/// settings.  Never who they are: no name, email address or account number.
/// </summary>
public static class ConciergeSituation
{
    /// <summary>The situation, as text for the model.</summary>
    /// <param name="page">The page's path, as "dashboard" or "portfolios/{id}".</param>
    /// <param name="ledger">The person's ledger; null without one.</param>
    public static string Describe(string page, LedgerView? ledger)
    {
        var text = new StringBuilder("<situation>\n");
        var open = OpenPortfolio(page, ledger);
        text.Append(CultureInfo.InvariantCulture, $"Page: {(open is null ? page.Split('/')[0] : $"the portfolio \"{open.Name}\"")}\n");
        if (ledger is null)
        {
            text.Append("Their accounts can't be read right now.\n");
        }
        else if (IsNew(ledger))
        {
            text.Append("New here: no portfolio yet. The dashboard shows the card \"Invest your first $1,000,000\".\n");
        }
        else
        {
            foreach (var portfolio in All(ledger.Portfolios))
            {
                text.Append(CultureInfo.InvariantCulture, $"Portfolio \"{portfolio.Name}\": worth {Currencies.Format(portfolio.MarketValue, portfolio.Currency)}; {Strategy(portfolio)}\n");
            }
        }

        return text.Append("</situation>").ToString();
    }

    /// <summary>Whether the household is empty, as someone's is when they have just signed up.</summary>
    public static bool IsNew(LedgerView? ledger) => ledger is { Portfolios.Count: 0, Unfiled.Count: 0, TopCharts.Count: 0 };

    /// <summary>The portfolio whose own page this is; null on any other page.</summary>
    public static PortfolioView? OpenPortfolio(string page, LedgerView? ledger) =>
        page.Split('/') is ["portfolios", var id] && Guid.TryParse(id, out var portfolioId) ? LedgerProjection.FindPortfolio(ledger, portfolioId) : null;

    /// <summary>Every portfolio, with the ones inside it after it.</summary>
    public static IEnumerable<PortfolioView> All(IEnumerable<PortfolioView> portfolios) =>
        portfolios.SelectMany(portfolio => All(portfolio.Portfolios).Prepend(portfolio));

    private static string Strategy(PortfolioView portfolio) => Management.Of(portfolio.Model) switch
    {
        ManagedAs.PersonalIndex => string.Create(
            CultureInfo.InvariantCulture,
            $"personal index, committed at {portfolio.Model?.Companies ?? 0} companies, ranked by {Management.RankingLabel(portfolio.Model?.IndexCode)}, volatility target {(portfolio.Model?.VolatilityTarget ?? 0m) * 100m:0}%."),
        ManagedAs.TargetWeights => "target weights.",
        ManagedAs.AsParent => "managed as the portfolio above it.",
        _ => "manual.",
    };
}
