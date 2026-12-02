// <copyright file="LedgerTokenWithoutRequestTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Ledger;

public class LedgerTokenWithoutRequestTests(CredentialedLedgerSiteFactory factory) : IClassFixture<CredentialedLedgerSiteFactory>
{
    /// <summary>
    /// The live ledger asks for the person's token with no request in hand (it outlives the page that started it): the
    /// site's real token acquisition still answers, asking a person whose token it lacks to sign in again.
    /// </summary>
    [Fact]
    public async Task TheTokenIsAskedForWithoutARequest()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", "00000000-0000-0000-0000-0000000000ab"), new Claim("tid", "d400d921-89c1-4c47-8d91-16c7c2ed76cb")],
            "Test"));
        Assert.Null(factory.Services.GetRequiredService<IHttpContextAccessor>().HttpContext);

        var exception = await Record.ExceptionAsync(() => factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(user, TestContext.Current.CancellationToken));

        Assert.True(
            exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException,
            exception?.ToString());
    }
}
