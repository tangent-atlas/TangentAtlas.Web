// <copyright file="LedgerSignInTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

public class LedgerSignInTests(LedgerSiteFactory factory) : IClassFixture<LedgerSiteFactory>
{
    private readonly HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task SignInAsksForACodeAndThePersonsLedgerPermissions()
    {
        var response = await this.client.GetAsync("/account/signin", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Uri.UnescapeDataString(response.Headers.Location!.ToString());
        Assert.StartsWith(ConfiguredSiteFactory.AuthorizationEndpoint, location);
        Assert.Contains($"client_id={ConfiguredSiteFactory.ClientId}", location);
        Assert.Contains("response_type=code", location);
        Assert.Contains("offline_access", location);
        Assert.Contains("email", location);
        Assert.All(LedgerSiteFactory.Scope.Split(' '), scope => Assert.Contains(scope, location));   // to read and to write
        Assert.Contains("code_challenge=", location);   // PKCE
    }

    /// <summary>
    /// The ID token's claims keep Entra's names (oid, name, email): Microsoft.Identity.Web brings a token handler of its
    /// own, which would otherwise rename oid, and sign-in would fail for want of it (found signing in, November 15).
    /// </summary>
    [Fact]
    public async Task TheIdTokensClaimsKeepEntrasNames()
    {
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>>()
            .Get(Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectDefaults.AuthenticationScheme);
        var token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(
            """{"oid":"00000000-0000-0000-0000-0000000000aa","name":"Pat","email":"pat@example.com"}""");
        var parameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            SignatureValidator = (text, _) => new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(text),
        };

        var result = await options.TokenHandler.ValidateTokenAsync(token, parameters);

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal("00000000-0000-0000-0000-0000000000aa", result.ClaimsIdentity.FindFirst("oid")?.Value);
        Assert.Equal("pat@example.com", result.ClaimsIdentity.FindFirst("email")?.Value);
    }

    [Fact]
    public async Task SignUpStillOpensTheUserFlowOnItsSignUpPage()
    {
        var response = await this.client.GetAsync("/account/signup?understood=yes", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("prompt=create", response.Headers.Location!.ToString());
    }
}
