// <copyright file="SignedInLedgerSiteFactory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Ledger;

/// <summary>A person signed in to the ledger-connected site; the ledger and the identity provider are stand-ins.</summary>
public class SignedInLedgerSiteFactory : LedgerSiteFactory
{
    public StandInLedger Ledger { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // Each request starts the person's live ledger afresh, so a test sees the stand-in as that test set it.
        builder.UseSetting("Ledger:KeepAlive", "00:00:00");
        builder.UseSetting("Ledger:TenantRefresh", "00:00:00.200");
        builder.ConfigureServices(services =>
        {
            SignedInSiteFactory.SignIn(services);
            services.AddSingleton<ITokenAcquisition>(new StandInTokens());
            services.AddHttpClient(LiveLedgers.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => this.Ledger);
        });
    }

    /// <summary>Hands out a fixed token; the stand-in ledger checks it.</summary>
    private sealed class StandInTokens : ITokenAcquisition
    {
        public Task<string> GetAccessTokenForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            Task.FromResult(scopes.SequenceEqual(Scope.Split(' ')) && authenticationScheme == "OpenIdConnect" ? "the-persons-token" : "wrong-scope-or-scheme");

        public Task<Microsoft.Identity.Client.AuthenticationResult> GetAuthenticationResultForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public Task<string> GetAccessTokenForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public Task<Microsoft.Identity.Client.AuthenticationResult> GetAuthenticationResultForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null) =>
            throw new NotSupportedException();

        public void ReplyForbiddenWithWwwAuthenticateHeader(IEnumerable<string> scopes, Microsoft.Identity.Client.MsalUiRequiredException msalServiceException, string? authenticationScheme, HttpResponse? httpResponse = null) =>
            throw new NotSupportedException();

        public string GetEffectiveAuthenticationScheme(string? authenticationScheme) => authenticationScheme ?? "OpenIdConnect";

        public Task ReplyForbiddenWithWwwAuthenticateHeaderAsync(IEnumerable<string> scopes, Microsoft.Identity.Client.MsalUiRequiredException msalServiceException, HttpResponse? httpResponse = null) =>
            throw new NotSupportedException();
    }
}
