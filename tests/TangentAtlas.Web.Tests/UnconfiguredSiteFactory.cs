// <copyright file="UnconfiguredSiteFactory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>The site with no identity provider: nobody can sign in.</summary>
public class UnconfiguredSiteFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("IdentityProvider:Authority", string.Empty);
        builder.UseSetting("IdentityProvider:ClientId", string.Empty);
        TestLogging.WithoutEventLog(builder);
    }
}
