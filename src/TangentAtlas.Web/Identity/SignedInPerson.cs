// <copyright file="SignedInPerson.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Identity;

using System.Security.Claims;

/// <summary>What the pages show of the signed-in person, from their ID token's claims.</summary>
public sealed record SignedInPerson(string ObjectId, string? Email, string DisplayName)
{
    public static SignedInPerson? From(ClaimsPrincipal user)
    {
        var objectId = user.FindFirst(SiteSignIn.ObjectIdClaim)?.Value;
        if (string.IsNullOrEmpty(objectId))
        {
            return null;
        }

        var email = user.FindFirst("email")?.Value ?? user.FindFirst("preferred_username")?.Value;
        return new SignedInPerson(objectId, email, ChosenNameOf(user) ?? email ?? "there");
    }

    /// <summary>The display name the person signed up with; null if they were never asked for one.</summary>
    public static string? ChosenNameOf(ClaimsPrincipal user)
    {
        // An email sign-up that collects no name leaves Entra's placeholder, "unknown".
        var name = user.FindFirst("name")?.Value;
        return string.IsNullOrWhiteSpace(name) || string.Equals(name, "unknown", StringComparison.OrdinalIgnoreCase) ? null : name;
    }
}
