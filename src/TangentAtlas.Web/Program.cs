// <copyright file="Program.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
using System.Reflection;
using TangentAtlas.Web.Components;
using TangentAtlas.Web.Identity;
using TangentAtlas.Web.Ledger;
using TangentAtlas.Web.Pictures;

var builder = WebApplication.CreateBuilder(args);

// On a developer's computer, Deploy-EntraApplications.ps1 writes the external tenant's identifiers here.
if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddJsonFile(SiteSignIn.DeveloperSettingsPath, optional: true, reloadOnChange: false);
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSiteSignIn(builder.Configuration, builder.Environment);
builder.Services.AddPictures(builder.Configuration);

var app = builder.Build();

if (app.Services.GetService<DevelopmentSignInMarker>() is not null)
{
    Program.LogDevelopmentSignIn(app.Logger);
}
else if (!app.Services.GetRequiredService<IdentityProviderOptions>().IsConfigured)
{
    Program.LogNoIdentityProvider(app.Logger);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Partner preview: the site is shared by link only, so no page, file or redirect is to be indexed (decisions, October 22).
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});
app.UseStatusCodePagesWithReExecute("/not-found");
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();

// The commit the running site was built from, so a deployment can confirm the new build is the one answering.  Public: a
// commit ID reveals nothing about anyone.
var commit = typeof(Program).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion is { } informational
    && informational.IndexOf('+') is var plus and >= 0 && plus < informational.Length - 1
        ? informational[(plus + 1)..]
        : "development";
app.MapGet("/version", () => commit);
app.MapAccountEndpoints();
app.MapPictures();
app.MapContentsView();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

/// <summary>Visible to the tests' WebApplicationFactory.</summary>
/// <summary>The website's entry point; partial so the tests can start it.</summary>
public partial class Program
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "IdentityProvider:Authority and IdentityProvider:ClientId are not set: nobody can sign in, and the signed-in pages are refused.")]
    private static partial void LogNoIdentityProvider(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development: nobody signs in; the pages act as the local ledger's one person.  DevelopmentSignIn=false signs in for real.")]
    private static partial void LogDevelopmentSignIn(ILogger logger);
}
