// <copyright file="SiteSignInTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Authentication;
using TangentAtlas.Web.Identity;

/// <summary>The quiet test for a restart: a sign-in cookie older than the website has no token in its in-memory cache.</summary>
public class SiteSignInTests
{
    [Fact]
    public void ACookieFromBeforeTheWebsiteStartedIsSetAside()
    {
        var started = new DateTimeOffset(2026, 11, 29, 22, 42, 0, TimeSpan.Zero);
        Assert.True(SiteSignIn.IsFromBeforeStart(new AuthenticationProperties { IssuedUtc = started.AddHours(-1) }, started));
        Assert.True(SiteSignIn.IsFromBeforeStart(new AuthenticationProperties(), started));   // no issue time: can't be trusted
        Assert.False(SiteSignIn.IsFromBeforeStart(new AuthenticationProperties { IssuedUtc = started.AddSeconds(5) }, started));
        Assert.False(SiteSignIn.IsFromBeforeStart(new AuthenticationProperties { IssuedUtc = started }, started));
    }
}
