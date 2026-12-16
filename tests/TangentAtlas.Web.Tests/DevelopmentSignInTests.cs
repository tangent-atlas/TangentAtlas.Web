// <copyright file="DevelopmentSignInTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using TangentAtlas.Web.Identity;
using TangentAtlas.Web.Ledger;

/// <summary>The website on a developer's computer runs without sign-in; anywhere else it can't.</summary>
public sealed class DevelopmentSignInTests
{
    [Theory]
    [InlineData("Development", "http://127.0.0.1:5180", null, true)]
    [InlineData("Development", "http://localhost:5180", "true", true)]
    [InlineData("Development", "http://127.0.0.1:5180", "false", false)] // sign in for real
    [InlineData("Development", "https://ledger.example.com", null, false)] // the ledger in Azure
    [InlineData("Development", null, null, false)]
    [InlineData("Production", "http://127.0.0.1:5180", null, false)]
    [InlineData("Production", "http://127.0.0.1:5180", "false", false)]
    public void ItIsOnOnlyInDevelopmentWithALedgerOnThisComputer(string environment, string? server, string? setting, bool expected) =>
        Assert.Equal(expected, IsOn(environment, server, setting));

    [Theory]
    [InlineData("Production", "http://127.0.0.1:5180")]
    [InlineData("Staging", "http://127.0.0.1:5180")]
    [InlineData("Development", "https://ledger.example.com")]
    public void SwitchedOnAnywhereElseTheWebsiteDoesNotStart(string environment, string server) =>
        Assert.Throws<InvalidOperationException>(() => IsOn(environment, server, "true"));

    [Fact]
    public async Task SignInGoesStraightToThePage()
    {
        await using var site = new DevelopmentSite(IPAddress.Loopback);
        using var client = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        using var signIn = await client.GetAsync("/account/signin?returnUrl=%2Faccounts", TestContext.Current.CancellationToken);
        Assert.Equal("/accounts", signIn.Headers.Location?.OriginalString);
        using var elsewhere = await client.GetAsync("/account/signin?returnUrl=https%3A%2F%2Fexample.com", TestContext.Current.CancellationToken);
        Assert.Equal(AccountEndpoints.SignedInHome, elsewhere.Headers.Location?.OriginalString);
        using var page = await client.GetAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }

    [Theory]
    [InlineData("203.0.113.7", "localhost")]
    [InlineData("127.0.0.1", "attacker.example")]
    public async Task ARequestFromOrToAnotherComputerIsRefused(string remote, string host)
    {
        await using var site = new DevelopmentSite(IPAddress.Parse(remote));
        using var client = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri($"https://{host}") });
        using var page = await client.GetAsync("/dashboard", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, page.StatusCode);
    }

    private static bool IsOn(string environment, string? server, string? setting) => DevelopmentSignIn.IsOn(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [DevelopmentSignIn.SettingName] = setting }).Build(),
        new HostingEnvironment { EnvironmentName = environment },
        new LedgerOptions { Server = server });

    /// <summary>The site as it runs on a developer's computer, with its requests coming from an address; no ledger answers it.</summary>
    private sealed class DevelopmentSite(IPAddress remote) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(DevelopmentSignIn.SettingName, "true");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Ledger:Server"] = "http://127.0.0.1:1/" }));
            TestLogging.WithoutEventLog(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new From(remote)));
        }
    }

    private sealed class From(IPAddress remote) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => application =>
        {
            application.Use((HttpContext context, RequestDelegate following) =>
            {
                context.Connection.RemoteIpAddress = remote;
                return following(context);
            });
            next(application);
        };
    }
}
