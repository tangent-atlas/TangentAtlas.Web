// <copyright file="PortfolioDrafts.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// The changes held on a portfolio's page and not yet committed, kept while the person goes elsewhere in the site (to the
/// portfolio's settings, say) and given back when they return (founder, December 8).  One per browser tab's connection: a
/// reload or a new tab starts clean, and Commit Changes or Discard clears it.
/// </summary>
public sealed class PortfolioDrafts
{
    private readonly Dictionary<Guid, PortfolioDraft> drafts = [];

    /// <summary>Raised when a portfolio's dials are turned from outside its page: the portfolio, its companies, its volatility target in percent and its ranking, null for each left as it is.</summary>
    public event Action<Guid, int?, decimal?, string?>? Turned;

    /// <summary>Keeps a portfolio's changes; none (or an empty draft) forgets them.</summary>
    public void Keep(Guid portfolioId, PortfolioDraft? draft)
    {
        if (draft is null || draft.IsEmpty)
        {
            this.drafts.Remove(portfolioId);
        }
        else
        {
            this.drafts[portfolioId] = draft;
        }
    }

    /// <summary>
    /// Turns a personal index's dials for the person, uncommitted, as they would themselves: on the portfolio's page if it is
    /// open (<see cref="Turned"/>), and in what is kept for it, for when it opens.  A dial that is null stays as it is.
    /// </summary>
    public void Turn(PortfolioView portfolio, int? companies, decimal? risk, string? indexCode)
    {
        ArgumentNullException.ThrowIfNull(portfolio);
        var draft = this.Find(portfolio.PortfolioId) ?? new PortfolioDraft(null, null, null, [], [], new Dictionary<string, decimal>());
        this.Keep(portfolio.PortfolioId, draft with
        {
            Mode = Management.Of(portfolio.Model) == ManagedAs.PersonalIndex ? null : ManagedAs.PersonalIndex,
            Companies = companies ?? draft.Companies,
            Risk = risk ?? draft.Risk,
            IndexCode = indexCode ?? draft.IndexCode,
            Added = [],
            Removed = [],
            Weights = new Dictionary<string, decimal>(),
        });
        this.Turned?.Invoke(portfolio.PortfolioId, companies, risk, indexCode);
    }

    /// <summary>Gets a portfolio's kept changes; null when there are none.</summary>
    public PortfolioDraft? Find(Guid portfolioId) => this.drafts.GetValueOrDefault(portfolioId);
}
