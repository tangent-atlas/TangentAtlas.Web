// <copyright file="CredentialedLedgerSiteFactory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Hosting;

/// <summary>
/// The ledger-connected site with a credential it can load: a throwaway certificate, put in the current user's store for
/// the test and taken out after it.
/// </summary>
public class CredentialedLedgerSiteFactory : ConfiguredSiteFactory
{
    private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 certificate;

    public CredentialedLedgerSiteFactory()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=Tangent Atlas Website (test)", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        this.certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null, System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.PersistKeySet);
        using var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
        store.Add(this.certificate);
    }

    public override async ValueTask DisposeAsync()
    {
        using (var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser))
        {
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
            store.Remove(this.certificate);
        }

        this.certificate.Dispose();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Ledger:Server", "http://ledger.test/");
        builder.UseSetting("Ledger:Scope", LedgerSiteFactory.Scope);
        builder.UseSetting("Ledger:CertificateThumbprint", this.certificate.Thumbprint);
        base.ConfigureWebHost(builder);
    }
}
