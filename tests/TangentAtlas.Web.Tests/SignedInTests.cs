// <copyright file="SignedInTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

public class SignedInTests(SignedInSiteFactory factory) : IClassFixture<SignedInSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task TheSignedInPageSaysWhereTheBetaStands()
    {
        var html = await this.client.GetStringAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.Contains(">Members</h2>", html);
        Assert.Contains("action=\"/account/signout\"", html);
    }

    [Fact]
    public async Task TheOldAddressOfTheSignedInPageGoesToTheDashboard()
    {
        var response = await this.client.GetAsync("/accounts", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/dashboard", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task TheLandingPageSendsSomeoneSignedInToTheirDashboard()
    {
        var response = await this.client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/dashboard", response.Headers.Location!.ToString());
    }
}
