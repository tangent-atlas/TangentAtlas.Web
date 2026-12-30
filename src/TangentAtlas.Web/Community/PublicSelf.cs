// <copyright file="PublicSelf.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using System.Security.Claims;
using TangentAtlas.Web.Identity;
using TangentAtlas.Web.Ledger;

/// <summary>
/// The signed-in person, shared by the parts of one connection that show them: their picture and display name in the top
/// bar, their settings, and the portfolio they have published.  Read once, then kept as the pages change it.  There is one
/// display name (founder, December 30): the first time, the ledger is given the one they signed up with.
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

    /// <summary>Gets the name others see; null until they choose one, when the site calls them what they signed in with.</summary>
    public string? DisplayName => this.Profile?.DisplayName;

    /// <summary>Gets why the ledger didn't take the display name they signed up with, in words for them; null if it did.</summary>
    public string? DisplayNameProblem { get; private set; }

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
        (this.Profile, this.DisplayNameProblem) = (profile, null);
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
        if (this.DisplayName is null && SignedInPerson.ChosenNameOf(user) is { } name)
        {
            try
            {
                this.Profile = await client.SetDisplayNameAsync(user, name, CancellationToken.None);
            }
            catch (LedgerWriteException exception)
            {
                // Taken, or not allowed: Entra can't tell.  Their settings say why and ask for another.
                this.DisplayNameProblem = exception.Message;
            }
        }

        this.Changed?.Invoke();
    }
}
