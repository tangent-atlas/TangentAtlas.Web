// <copyright file="LedgerOptions.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

/// <summary>
/// The ledger the signed-in pages read, as the signed-in person.  Identifiers only, plus where the website's credential
/// is: TangentAtlas.Platform's Deploy-EntraApplications.ps1 writes them to %APPDATA%\TangentAtlas\website.json on a
/// developer's computer.  Without them the site signs people in as before (an ID token only) and shows no ledger data.
/// </summary>
public sealed class LedgerOptions
{
    public const string SectionName = "Ledger";

    /// <summary>Gets or sets the ledger server, such as http://127.0.0.1:5180 (TangentAtlas.LedgerService's Start-LocalLedger.ps1).</summary>
    public string? Server { get; set; }

    /// <summary>
    /// Gets or sets the permissions the site asks for, as the person, separated by spaces: api://&lt;Ledger API client ID&gt;/Ledger.Read
    /// and api://&lt;Ledger API client ID&gt;/Ledger.Write (the site reads the ledger and, through the person's actions,
    /// changes it).
    /// </summary>
    public string? Scope { get; set; }

    /// <summary>Gets the permissions in <see cref="Scope"/>, one by one.</summary>
    public IReadOnlyList<string> Scopes => (this.Scope ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Gets or sets the thumbprint of the website's development certificate, in the current user's personal store with a private key
    /// that cannot be exported: how the site proves itself on a developer's computer when it redeems a sign-in's code.
    /// </summary>
    public string? CertificateThumbprint { get; set; }

    /// <summary>
    /// Gets or sets in Azure, the vault that holds the website's certificate (https://kv-tangentatlas-prod.vault.azure.net/).  The site
    /// reads it as its managed identity (AZURE_CLIENT_ID names it); nothing secret is in its settings.
    /// </summary>
    public string? KeyVaultUrl { get; set; }

    /// <summary>Gets or sets the certificate's name in that vault.</summary>
    public string? KeyVaultCertificateName { get; set; }

    /// <summary>
    /// Gets or sets how long a person's live ledger keeps running after their last page closes, so the next page (or the same page
    /// reconnecting) starts from it rather than from a new snapshot.  Zero stops it at once.
    /// </summary>
    public TimeSpan KeepAlive { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets how often a person's live ledger reads their list of tenants again, so a tenant they join (an account being
    /// linked) appears on their pages without a reload.  Changes inside a tenant arrive at once; only joining waits.
    /// </summary>
    public TimeSpan TenantRefresh { get; set; } = TimeSpan.FromSeconds(10);

    public bool IsConfigured =>
        Uri.TryCreate(this.Server, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(this.Scope)
        && (this.HasVaultCertificate || !string.IsNullOrWhiteSpace(this.CertificateThumbprint));

    private bool HasVaultCertificate => Uri.TryCreate(this.KeyVaultUrl, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(this.KeyVaultCertificateName);

    /// <summary>The website's credential, as Microsoft.Identity.Web describes it: the vault's certificate, or the store's.</summary>
    public CredentialDescription Credential() => this.HasVaultCertificate
        ? CertificateDescription.FromKeyVault(this.KeyVaultUrl!, this.KeyVaultCertificateName!)
        : CertificateDescription.FromStoreWithThumbprint(this.CertificateThumbprint!, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser, System.Security.Cryptography.X509Certificates.StoreName.My);
}
