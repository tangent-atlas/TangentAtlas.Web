// <copyright file="Initials.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

/// <summary>The letters shown for someone without a picture.</summary>
public static class Initials
{
    /// <summary>The first letters of a name's first two words: "GH" for Green Heron.</summary>
    public static string Of(string? name)
    {
        var words = (name ?? string.Empty).Split([' ', '@', '.', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => (words[0][..1] + words[1][..1]).ToUpperInvariant(),
        };
    }
}
