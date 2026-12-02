// <copyright file="LedgerSiteFactory.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Hosting;

/// <summary>The site connected to a ledger: sign-in returns a code; the signed-in page reads the ledger as the person.</summary>
public class LedgerSiteFactory : ConfiguredSiteFactory
{
    public const string Scope = "api://99999999-8888-7777-6666-555555555555/Ledger.Read api://99999999-8888-7777-6666-555555555555/Ledger.Write";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Ledger:Server", "http://ledger.test/");
        builder.UseSetting("Ledger:Scope", Scope);
        builder.UseSetting("Ledger:CertificateThumbprint", "0000000000000000000000000000000000000000");
        base.ConfigureWebHost(builder);
    }
}
