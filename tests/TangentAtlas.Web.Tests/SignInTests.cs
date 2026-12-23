// <copyright file="SignInTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

public class SignInTests(ConfiguredSiteFactory factory) : IClassFixture<ConfiguredSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task TheSignedInPageSendsAStrangerToTheExternalTenant()
    {
        var response = await this.client.GetAsync("/dashboard", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith(ConfiguredSiteFactory.AuthorizationEndpoint, location);
        Assert.Contains($"client_id={ConfiguredSiteFactory.ClientId}", location);
        Assert.Contains("response_type=id_token", location);
        Assert.Contains("response_mode=form_post", location);
        Assert.DoesNotContain("prompt=create", location);
    }

    [Fact]
    public async Task SignUpOpensTheUserFlowOnItsSignUpPage()
    {
        var response = await this.client.GetAsync("/account/signup?understood=yes", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith(ConfiguredSiteFactory.AuthorizationEndpoint, location);
        Assert.Contains("prompt=create", location);
    }

    [Fact]
    public async Task SignInGoesToTheExternalTenant()
    {
        var response = await this.client.GetAsync("/account/signin", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(ConfiguredSiteFactory.AuthorizationEndpoint, response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task SignOutRefusesARequestWithoutTheFormToken()
    {
        var logged = factory.Logs.Entries.Count;
        var response = await this.client.PostAsync("/account/signout", new FormUrlEncodedContent([]), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(factory.Logs.Since(logged), entry => entry.Level == LogLevel.Warning && entry.Category.StartsWith("Microsoft.AspNetCore.Antiforgery", StringComparison.Ordinal));
    }
}
