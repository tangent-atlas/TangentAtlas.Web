// <copyright file="NoTenantTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// A person who belongs to no tenant.  A site of its own, for the same reason as <see cref="NothingStarredTests"/>.
/// </summary>
public class NoTenantTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    [Fact]
    public async Task APersonWithNoTenantSeesThePageAsBefore()
    {
        factory.Ledger.IsMember = false;
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("Paper money", html);
        Assert.Contains(">Members</h2>", html);
        Assert.DoesNotContain("Linking accounts", html);   // just Members and "+ New" (founder, November 28)
        Assert.DoesNotContain("Nothing here yet", html);
    }
}
