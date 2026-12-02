// <copyright file="SignedInSiteFactory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>The site with a person already signed in, through a test scheme that stands in for the cookie.</summary>
public class SignedInSiteFactory : ConfiguredSiteFactory
{
    public static readonly Claim[] Claims =
    [
        new("oid", "00000000-0000-0000-0000-000000000001"),
        new("name", "unknown"),
        new("email", "pat@example.com"),
    ];

    /// <summary>Signs every request in as the person of <see cref="Claims"/>.</summary>
    public static void SignIn(IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SignedInHandler>(SignedInHandler.SchemeName, _ => { });
        services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = SignedInHandler.SchemeName;
            options.DefaultAuthenticateScheme = SignedInHandler.SchemeName;
        });
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(SignIn);
    }

    private sealed class SignedInHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "SignedIn";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(Claims, SchemeName, "name", "roles")), SchemeName)));
    }
}
