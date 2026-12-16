// <copyright file="DevelopmentSignIn.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Identity;

using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using TangentAtlas.Web.Ledger;

/// <summary>
/// The website on a developer's computer, without sign-in (founder, December 15: the local development environment doesn't
/// authenticate the user): everyone there is the local ledger's one person.  It is on in the Development environment when the
/// ledger is on this computer, and answers only requests from this computer; <see cref="SettingName"/>=false signs people in
/// for real.  Anywhere else, the website doesn't start with it on.
/// </summary>
public sealed class DevelopmentSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The setting: false signs people in for real on a developer's computer.</summary>
    public const string SettingName = "DevelopmentSignIn";

    /// <summary>The scheme's name.</summary>
    public const string SchemeName = "Development";

    /// <summary>The header that tells the ledger's development server who is calling, and its one person (DevelopmentCallers).</summary>
    public const string CallerHeader = "Development-Caller";

    /// <summary>The ledger's one person.</summary>
    public const string Caller = "person";

    /// <summary>Who the pages take the person to be.  The ledger decides for itself who its one person is.</summary>
    private static readonly Claim[] Person =
    [
        new(SiteSignIn.ObjectIdClaim, "00000000-0000-0000-0000-0000000de101"),
        new("name", "Local Development"),
    ];

    /// <summary>Whether the website runs without sign-in.</summary>
    /// <exception cref="InvalidOperationException">It is switched on outside Development, or for a ledger elsewhere.</exception>
    public static bool IsOn(IConfiguration configuration, IHostEnvironment environment, LedgerOptions ledger)
    {
        var setting = configuration.GetValue<bool?>(SettingName);
        var isPossible = environment.IsDevelopment() && Uri.TryCreate(ledger.Server, UriKind.Absolute, out var server) && server.IsLoopback;
        return setting == true && !isPossible
            ? throw new InvalidOperationException($"{SettingName} is on, but this isn't the Development environment with a ledger on this computer: the website never runs without sign-in anywhere else.")
            : isPossible && setting != false;
    }

    /// <summary>Whether a request came from this computer, to a name of this computer.</summary>
    public static bool IsLocal(IPAddress? remote, string host) =>
        remote is not null && IPAddress.IsLoopback(remote)
        && (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address)));

    /// <inheritdoc/>
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(
        IsLocal(this.Context.Connection.RemoteIpAddress, this.Request.Host.Host)
            ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(Person, SchemeName, "name", null)), SchemeName))
            : AuthenticateResult.NoResult());
}
