// <copyright file="PublicSelf.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using System.Security.Claims;
using TangentAtlas.Web.Ledger;
using TangentAtlas.Web.People;

/// <summary>
/// The signed-in person, shared by the parts of one connection that show them: their picture and what we call them in the top
/// bar, their settings, and the portfolio they have published.  Read once, then kept as the pages change it.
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

    /// <summary>Gets what the site calls them; null to use the name they signed in with.  Others never see it.</summary>
    public string? DisplayName { get; private set; }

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

    /// <summary>Takes the display name the person has just changed.</summary>
    public void SetDisplayName(string? displayName)
    {
        this.DisplayName = displayName;
        this.Changed?.Invoke();
    }

    /// <summary>Publishes a portfolio, in place of any they had published.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't; the message says why.</exception>
    public async Task PublishAsync(ClaimsPrincipal user, Guid tenantId, Guid portfolioId)
    {
        this.Entry = await services.GetRequiredService<CommunityClient>().PublishAsync(user, tenantId, portfolioId, CancellationToken.None);
        this.Changed?.Invoke();
    }

    /// <summary>Takes their portfolio off the leaderboard, with everything measured for it.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't.</exception>
    public async Task UnpublishAsync(ClaimsPrincipal user)
    {
        await services.GetRequiredService<CommunityClient>().RemoveEntryAsync(user, CancellationToken.None);
        this.Entry = null;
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
        try
        {
            this.DisplayName = (await services.GetRequiredService<PersonDetailsClient>().GetAsync(user, CancellationToken.None))?.DisplayName;
        }
        catch (LedgerUnavailableException)
        {
            // The name they signed in with will do; their settings say what is wrong.
        }

        this.Changed?.Invoke();
    }
}
