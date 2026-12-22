// <copyright file="PublicSelf.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using System.Security.Claims;
using TangentAtlas.Web.Ledger;

/// <summary>
/// How the signed-in person appears to others, shared by the parts of one connection that show it: the picture in the top
/// bar, their profile, and the portfolio they have published.  Read once, then kept as the pages change it.
/// </summary>
/// <param name="services">Where the ledger's client is found, when the site has a ledger.</param>
public sealed class PublicSelf(IServiceProvider services)
{
    private Task? loading;

    /// <summary>Raised when the profile or the published portfolio changes.</summary>
    public event Action? Changed;

    /// <summary>Gets their profile; null if they have none, or it hasn't been read.</summary>
    public ProfileAnswer? Profile { get; private set; }

    /// <summary>Gets the portfolio they have published; null if none, or it hasn't been read.</summary>
    public EntryAnswer? Entry { get; private set; }

    /// <summary>Gets a value indicating whether they have been read, so nothing there means there is nothing.</summary>
    public bool IsLoaded => this.loading is { IsCompletedSuccessfully: true };

    /// <summary>Reads them, once; every caller waits for the same reading.  One that failed is tried again by the next.</summary>
    /// <exception cref="LedgerUnavailableException">The ledger couldn't be read.</exception>
    public Task LoadAsync(ClaimsPrincipal user)
    {
        if (this.loading is null or { IsFaulted: true } or { IsCanceled: true })
        {
            this.loading = this.ReadAsync(user);
        }

        return this.loading;
    }

    /// <summary>Takes a profile the person has just changed.</summary>
    public void Set(ProfileAnswer? profile)
    {
        this.Profile = profile;
        this.Changed?.Invoke();
    }

    /// <summary>Takes a portfolio they have just published, or null for one taken down.</summary>
    public void Set(EntryAnswer? entry)
    {
        this.Entry = entry;
        this.Changed?.Invoke();
    }

    private async Task ReadAsync(ClaimsPrincipal user)
    {
        if (services.GetService<CommunityClient>() is not { } client)
        {
            throw new LedgerUnavailableException("The site isn't connected to a ledger.");
        }

        var profile = client.GetProfileAsync(user, CancellationToken.None);
        var entry = client.GetEntryAsync(user, CancellationToken.None);
        await Task.WhenAll(profile, entry);
        (this.Profile, this.Entry) = (await profile, await entry);
        this.Changed?.Invoke();
    }
}
