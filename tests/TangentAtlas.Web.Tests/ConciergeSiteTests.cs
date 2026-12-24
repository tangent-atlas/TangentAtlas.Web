// <copyright file="ConciergeSiteTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Concierge;

/// <summary>The concierge in the site: there only with a key, and disclosed on the privacy page.</summary>
public sealed class ConciergeSiteTests : IDisposable
{
    private readonly SignedInLedgerSiteFactory factory = new();

    public void Dispose() => this.factory.Dispose();

    [Theory]
    [InlineData("", false)]
    [InlineData("test", true)]
    public async Task ItIsThereOnlyWithAKey(string key, bool isThere)
    {
        using var site = this.factory.WithWebHostBuilder(builder => builder.UseSetting("Concierge:ApiKey", key));
        using var response = await site.CreateClient().GetAsync(new Uri("/dashboard", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = site.Services.CreateScope();
        Assert.Equal(isThere, scope.ServiceProvider.GetService<ConciergeChat>() is not null);
    }

    [Fact]
    public async Task ThePrivacyPageSaysWhoAnswersAndWhatTheySee()
    {
        var html = await this.factory.CreateClient().GetStringAsync("/privacy", TestContext.Current.CancellationToken);
        Assert.Contains("id=\"concierge\"", html, StringComparison.Ordinal);
        Assert.Contains("https://www.anthropic.com", html, StringComparison.Ordinal);
    }
}
