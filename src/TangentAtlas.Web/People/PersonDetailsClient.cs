// <copyright file="PersonDetailsClient.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.People;

using System.Security.Claims;
using TangentAtlas.Web.Ledger;

/// <summary>A person's own details, read and changed in the ledger as the person.  Nobody else can.</summary>
/// <param name="httpClients">Makes the client that reaches the ledger.</param>
/// <param name="scopes">Where the person's tokens are found.</param>
/// <param name="options">The ledger's settings.</param>
public sealed class PersonDetailsClient(IHttpClientFactory httpClients, IServiceScopeFactory scopes, LedgerOptions options) : PersonalClient(httpClients, scopes, options)
{
    private const string Path = "v1/me/details";

    /// <summary>The person's details, empty until they give some; null if the ledger doesn't keep them.</summary>
    /// <exception cref="LedgerUnavailableException">The ledger didn't answer.</exception>
    public Task<PersonDetailsAnswer?> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        this.ReadAsync<PersonDetailsAnswer>(user, Path, cancellationToken);

    /// <summary>Replaces the person's details.</summary>
    /// <exception cref="LedgerWriteException">They weren't kept; the message says why.</exception>
    public Task<PersonDetailsAnswer> SaveAsync(ClaimsPrincipal user, PersonDetailsAnswer details, CancellationToken cancellationToken) =>
        this.WriteAsync<PersonDetailsAnswer>(user, HttpMethod.Put, Path, JsonContent.Create(details), "Your details weren't saved.", cancellationToken);
}
