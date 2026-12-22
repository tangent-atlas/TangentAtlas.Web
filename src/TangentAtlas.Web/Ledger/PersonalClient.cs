// <copyright file="PersonalClient.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;

/// <summary>Asks the ledger, as the person, for what is theirs and not a household's: it isn't part of the live ledger.</summary>
/// <param name="httpClients">Makes the client that reaches the ledger.</param>
/// <param name="scopes">Where the person's tokens are found.</param>
/// <param name="options">The ledger's settings.</param>
public abstract class PersonalClient(IHttpClientFactory httpClients, IServiceScopeFactory scopes, LedgerOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Reads an answer; null if there is none (404).</summary>
    protected async Task<T?> ReadAsync<T>(ClaimsPrincipal user, string path, CancellationToken cancellationToken)
        where T : class
    {
        using var response = await this.SendAsync(user, HttpMethod.Get, path, null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            : throw new LedgerUnavailableException($"The ledger answered {(int)response.StatusCode} to {path}.");
    }

    /// <summary>Makes a change and reads what the ledger answers with.</summary>
    protected async Task<T> WriteAsync<T>(ClaimsPrincipal user, HttpMethod method, string path, HttpContent content, string failure, CancellationToken cancellationToken)
    {
        using var response = await this.ChangeAsync(user, method, path, content, failure, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken) ?? throw new LedgerWriteException(failure);
    }

    /// <summary>Makes a change; the exception says why it wasn't made, in the ledger's words when they are for the person.</summary>
    protected async Task<HttpResponseMessage> ChangeAsync(ClaimsPrincipal user, HttpMethod method, string path, HttpContent? content, string failure, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await this.SendAsync(user, method, path, content, cancellationToken);
        }
        catch (LedgerUnavailableException exception)
        {
            throw new LedgerWriteException($"{failure} Try again in a minute.", exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new LedgerWriteException(await ReasonAsync(response, cancellationToken) ?? failure);
        }
    }

    /// <summary>Sends a request as the person.</summary>
    protected async Task<HttpResponseMessage> SendAsync(ClaimsPrincipal user, HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        AtlasLedger.Model.Ledger.AddContractHeaders(request.Headers);
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            var token = await scope.ServiceProvider.GetRequiredService<ITokenAcquisition>().GetAccessTokenForUserAsync(options.Scopes, authenticationScheme: OpenIdConnectDefaults.AuthenticationScheme, user: user);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await httpClients.CreateClient(LiveLedgers.HttpClientName).SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new LedgerUnavailableException("The ledger can't be reached right now.", exception);
        }
    }

    /// <summary>The ledger's own words for the person, when it refuses what they asked (its problem's detail).</summary>
    private static async Task<string?> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode is not (HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity))
        {
            return null;   // not written for the person
        }

        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return problem.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
