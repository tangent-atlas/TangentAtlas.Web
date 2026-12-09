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

    /// <summary>Gets a portfolio's kept changes; null when there are none.</summary>
    public PortfolioDraft? Find(Guid portfolioId) => this.drafts.GetValueOrDefault(portfolioId);
}
