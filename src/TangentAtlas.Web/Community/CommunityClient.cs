// <copyright file="CommunityClient.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using System.Net.Http.Headers;
using System.Security.Claims;
using TangentAtlas.Web.Ledger;

/// <summary>
/// What people choose to show one another, read and changed in the ledger as the person: their name and picture, the
/// portfolio they have published, and the leaderboard.  It is outside their households, so it isn't part of their live
/// ledger, and it is asked for each time.
/// </summary>
/// <param name="httpClients">Makes the client that reaches the ledger.</param>
/// <param name="scopes">Where the person's tokens are found.</param>
/// <param name="options">The ledger's settings.</param>
public sealed class CommunityClient(IHttpClientFactory httpClients, IServiceScopeFactory scopes, LedgerOptions options) : PersonalClient(httpClients, scopes, options)
{
    /// <summary>The most bytes the ledger takes in a picture.</summary>
    public const int LargestPicture = 300 * 1024;

    /// <summary>Which version of the publish switch's words the person agreed to; change it when they change.</summary>
    public const string Wording = "2026-12-23";

    /// <summary>The person's public profile; null if they have none.</summary>
    public Task<ProfileAnswer?> GetProfileAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        this.ReadAsync<ProfileAnswer>(user, "v1/me/profile", cancellationToken);

    /// <summary>The portfolio they have published; null if none.</summary>
    public Task<EntryAnswer?> GetEntryAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        this.ReadAsync<EntryAnswer>(user, "v1/me/leaderboard-entry", cancellationToken);

    /// <summary>A page of the leaderboard.</summary>
    /// <exception cref="LedgerUnavailableException">The ledger didn't answer with one.</exception>
    public async Task<BoardAnswer> GetBoardAsync(ClaimsPrincipal user, int page, CancellationToken cancellationToken) =>
        await this.ReadAsync<BoardAnswer>(user, $"v1/leaderboard?page={page}", cancellationToken) ?? throw new LedgerUnavailableException("The ledger has no leaderboard yet.");

    /// <summary>Someone's picture, a PNG; null if there is none.</summary>
    public async Task<byte[]?> GetPictureAsync(ClaimsPrincipal user, Guid avatarId, CancellationToken cancellationToken)
    {
        using var response = await this.SendAsync(user, HttpMethod.Get, $"v1/avatars/{avatarId}", null, cancellationToken);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(cancellationToken) : null;
    }

    /// <summary>Sets the name others see, making the person's profile the first time.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't take it; the message says why.</exception>
    public Task<ProfileAnswer> SetDisplayNameAsync(ClaimsPrincipal user, string displayName, CancellationToken cancellationToken) =>
        this.WriteAsync<ProfileAnswer>(user, HttpMethod.Put, "v1/me/profile", JsonContent.Create(new { displayName }), "Your display name wasn't saved.", cancellationToken);

    /// <summary>Replaces the person's picture, making their profile the first time.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't take it.</exception>
    public Task<ProfileAnswer> SetPictureAsync(ClaimsPrincipal user, byte[] png, CancellationToken cancellationToken)
    {
        var content = new ByteArrayContent(png);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return this.WriteAsync<ProfileAnswer>(user, HttpMethod.Put, "v1/me/profile/avatar", content, "Your picture wasn't saved.", cancellationToken);
    }

    /// <summary>Takes the person's picture away.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't.</exception>
    public async Task RemovePictureAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        using var response = await this.ChangeAsync(user, HttpMethod.Delete, "v1/me/profile/avatar", null, "Your picture wasn't removed.", cancellationToken);
    }

    /// <summary>Publishes a portfolio, in place of any the person had published.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't; the message says why.</exception>
    public Task<EntryAnswer> PublishAsync(ClaimsPrincipal user, Guid tenantId, Guid portfolioId, CancellationToken cancellationToken) =>
        this.WriteAsync<EntryAnswer>(user, HttpMethod.Put, $"v1/tenants/{tenantId}/leaderboard-entry", JsonContent.Create(new { portfolioId, wording = Wording }), "It wasn't published.", cancellationToken);

    /// <summary>Takes the person's portfolio off the leaderboard.</summary>
    /// <exception cref="LedgerWriteException">The ledger didn't.</exception>
    public async Task RemoveEntryAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        using var response = await this.ChangeAsync(user, HttpMethod.Delete, "v1/me/leaderboard-entry", null, "It wasn't removed from the leaderboard.", cancellationToken);
    }
}
