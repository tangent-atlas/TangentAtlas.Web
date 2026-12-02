// <copyright file="IdentityProviderOptions.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Identity;

/// <summary>
/// The external tenant people sign in to (Entra External ID).  Identifiers only: TangentAtlas.Platform's
/// Deploy-EntraApplications.ps1 sets them as the web app's settings (IdentityProvider__Authority, IdentityProvider__ClientId)
/// and, on a developer's computer, writes them to %APPDATA%\TangentAtlas\website.json.
/// </summary>
public sealed class IdentityProviderOptions
{
    public const string SectionName = "IdentityProvider";

    /// <summary>Gets or sets the tenant's issuer, https://&lt;tenant ID&gt;.ciamlogin.com/&lt;tenant ID&gt;/v2.0.</summary>
    public string? Authority { get; set; }

    /// <summary>Gets or sets the client ID of the 'Tangent Atlas Website' registration.</summary>
    public string? ClientId { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(this.Authority) && !string.IsNullOrWhiteSpace(this.ClientId);
}
