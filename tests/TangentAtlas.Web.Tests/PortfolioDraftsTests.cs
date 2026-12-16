// <copyright file="PortfolioDraftsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// A portfolio page's uncommitted changes outlive a visit to its settings (founder, December 8): kept per connection, per
/// portfolio, and forgotten once there is nothing to keep.
/// </summary>
public class PortfolioDraftsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();

    [Fact]
    public void ChangesAreKeptPerPortfolioUntilThereAreNone()
    {
        var drafts = new PortfolioDrafts();
        var dial = new PortfolioDraft(ManagedAs.PersonalIndex, 25, 18m, [], [], new Dictionary<string, decimal>());

        drafts.Keep(First, dial);
        Assert.Equal(dial, drafts.Find(First));
        Assert.Null(drafts.Find(Second));

        // What it is ranked by is a change like the dials (founder, December 15), kept across a visit to Settings.
        var ranked = new PortfolioDraft(null, null, null, [], [], new Dictionary<string, decimal>(), "TA500Q");
        Assert.False(ranked.IsEmpty);
        drafts.Keep(Second, ranked);
        Assert.Equal("TA500Q", drafts.Find(Second)?.IndexCode);

        // Committed or discarded: nothing left to keep.
        drafts.Keep(First, new PortfolioDraft(null, null, null, [], [], new Dictionary<string, decimal>()));
        Assert.Null(drafts.Find(First));
    }

    [Fact]
    public void EachConnectionHasItsOwn()
    {
        using var one = factory.Services.CreateScope();
        using var two = factory.Services.CreateScope();
        var drafts = one.ServiceProvider.GetRequiredService<PortfolioDrafts>();

        Assert.Same(drafts, one.ServiceProvider.GetRequiredService<PortfolioDrafts>());
        Assert.NotSame(drafts, two.ServiceProvider.GetRequiredService<PortfolioDrafts>());
    }
}
