// <copyright file="LedgerCredentialTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

public class LedgerCredentialTests
{
    [Fact]
    public void InAzureTheSiteProvesItselfWithTheVaultsCertificate()
    {
        var options = new TangentAtlas.Web.Ledger.LedgerOptions
        {
            Server = "https://app-tangentatlas-ledger-prod.azurewebsites.net",
            Scope = "api://e82d5369-e139-4fd8-8c2f-8b3b3faa0ee6/Ledger.Read",
            KeyVaultUrl = "https://kv-tangentatlas-prod.vault.azure.net/",
            KeyVaultCertificateName = "website-ledger-client",
        };

        Assert.True(options.IsConfigured);
        var credential = options.Credential();
        Assert.Equal(Microsoft.Identity.Abstractions.CredentialSource.KeyVault, credential.SourceType);
        Assert.Equal("website-ledger-client", credential.KeyVaultCertificateName);
    }

    [Fact]
    public void TheSiteAsksToReadAndToWriteTheLedger() =>
        Assert.Equal(
            ["api://x/Ledger.Read", "api://x/Ledger.Write"],
            new TangentAtlas.Web.Ledger.LedgerOptions { Scope = " api://x/Ledger.Read  api://x/Ledger.Write " }.Scopes);

    [Fact]
    public void WithoutACertificateTheLedgerIsNotConfigured() =>
        Assert.False(new TangentAtlas.Web.Ledger.LedgerOptions { Server = "https://ledger.example", Scope = "api://x/Ledger.Read" }.IsConfigured);
}
