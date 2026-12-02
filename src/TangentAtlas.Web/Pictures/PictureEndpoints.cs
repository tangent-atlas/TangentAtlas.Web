// <copyright file="PictureEndpoints.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Pictures;

/// <summary>Serves the pictures to people signed in: /pictures/{kind}/{name}.png, cached for a day.</summary>
public static class PictureEndpoints
{
    public static IServiceCollection AddPictures(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new PictureLibrary(configuration.GetSection(PictureOptions.SectionName).Get<PictureOptions>() ?? new()));
        return services;
    }

    public static IEndpointRouteBuilder MapPictures(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/pictures/{kind}/{name}", (string kind, string name, PictureLibrary library, HttpContext context) =>
        {
            if (!Enum.TryParse<PictureKind>(kind, ignoreCase: true, out var pictureKind)
                || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || library.File(pictureKind, name[..^4]) is not { } file)
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(library.Bytes(file.Path), "image/png");
        }).RequireAuthorization();   // third-party logos, shown to the people signed in only
        return endpoints;
    }
}
