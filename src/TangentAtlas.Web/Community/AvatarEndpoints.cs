// <copyright file="AvatarEndpoints.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using TangentAtlas.Web.Ledger;

/// <summary>
/// Serves people's pictures to people signed in: /avatars/{avatarId}.png.  Each upload has a new address, so a browser keeps
/// it for good.
/// </summary>
public static class AvatarEndpoints
{
    public static IEndpointRouteBuilder MapAvatars(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/avatars/{avatarId:guid}.png", async (Guid avatarId, HttpContext context, CancellationToken cancellationToken) =>
        {
            byte[]? picture = null;
            try
            {
                picture = context.RequestServices.GetService<CommunityClient>() is { } client ? await client.GetPictureAsync(context.User, avatarId, cancellationToken) : null;
            }
            catch (LedgerUnavailableException)
            {
                // Nothing to show just now; the page has its own words for that.
            }

            if (picture is null)
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(picture, "image/png");
        }).RequireAuthorization();
        return endpoints;
    }
}
