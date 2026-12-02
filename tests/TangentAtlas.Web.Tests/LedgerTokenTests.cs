// <copyright file="LedgerTokenTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Ledger;

public class LedgerTokenTests(CredentialedLedgerSiteFactory factory) : IClassFixture<CredentialedLedgerSiteFactory>
{
    /// <summary>
    /// The site's real token acquisition, for a person whose token it doesn't hold (as after a restart): it asks them to
    /// sign in again, rather than failing for want of its settings (found signing in, November 15: the default scheme is
    /// the cookie, which has none).
    /// </summary>
    [Fact]
    public async Task APersonWhoseTokenTheSiteLacksIsAskedToSignInAgain()
    {
        using var scope = factory.Services.CreateScope();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost", 7062);
        context.Request.Path = "/accounts";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", "00000000-0000-0000-0000-0000000000aa"), new Claim("tid", "d400d921-89c1-4c47-8d91-16c7c2ed76cb")],
            "Test"));
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var ledgers = scope.ServiceProvider.GetRequiredService<LiveLedgers>();

        var exception = await Record.ExceptionAsync(() => ledgers.AcquireAsync(context.User, TestContext.Current.CancellationToken));

        Assert.True(
            exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException,
            exception?.ToString());
    }
}
