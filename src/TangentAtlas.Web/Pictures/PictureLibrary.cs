// <copyright file="PictureLibrary.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Pictures;

using System.Text.RegularExpressions;

/// <summary>
/// Finds the picture for a thing, if there is one, and serves it.  Pages ask for a picture's address; with none, they
/// show the thing's letters instead.  Names are matched as the icon set spells them: upper case, and a class share's
/// punctuation dropped (BRK-B and BRK.B are BRKB).
/// </summary>
public sealed partial class PictureLibrary
{
    private static readonly Dictionary<PictureKind, string> Folders = new()
    {
        [PictureKind.Ticker] = "ticker_icons",
        [PictureKind.Currency] = "forex_icons",
        [PictureKind.Crypto] = "crypto_icons",
    };

    /// <summary>
    /// Currencies shown with another's picture: the Play Money Dollar with the US flag, as it is written with "$" (founder,
    /// November 27).
    /// </summary>
    private static readonly Dictionary<string, string> CurrencyPictures = new(StringComparer.Ordinal) { ["PMD"] = "USD" };

    private readonly string? root;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> prepared = new();

    public PictureLibrary(PictureOptions options)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        this.root = new[]
            {
                options.Path,
                System.IO.Path.Combine(AppContext.BaseDirectory, "pictures"),
                System.IO.Path.Combine(home, "source", "repos", "nvstly", "icons"),
                System.IO.Path.Combine(home, "source", "repos", "icons"),
            }
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(System.IO.Path.Combine(path, "ticker_icons")));
    }

    /// <summary>Gets a value indicating whether whether a folder of pictures was found.</summary>
    public bool IsAvailable => this.root is not null;

    /// <summary>The letters that stand in for a picture: up to four of the code's, or "$" for a dollar (the ticker USD is a fund's, not the dollar).</summary>
    public static string Letters(PictureKind kind, string code) => kind == PictureKind.Currency && code.Trim().ToUpperInvariant() is "USD" or "PMD" ? "$" : Punctuation().Replace(code.ToUpperInvariant(), string.Empty) is { Length: > 0 } letters ? letters[..Math.Min(4, letters.Length)] : "?";

    /// <summary>The address of a thing's picture, or null if there is none.</summary>
    public string? Address(PictureKind kind, string? code) =>
        this.File(kind, code) is { } found ? $"/pictures/{kind.ToString().ToLowerInvariant()}/{found.Name}" : null;

    /// <summary>The file of a thing's picture, or null if there is none.</summary>
    public (string Path, string Name)? File(PictureKind kind, string? code)
    {
        if (this.root is null || string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var upper = code.Trim().ToUpperInvariant();
        if (kind == PictureKind.Currency && CurrencyPictures.TryGetValue(upper, out var shown))
        {
            upper = shown;
        }

        foreach (var name in new[] { upper, Punctuation().Replace(upper, string.Empty) }.Distinct())
        {
            if (!SafeName().IsMatch(name))
            {
                continue;
            }

            var path = System.IO.Path.Combine(this.root, Folders[kind], name + ".png");
            if (System.IO.File.Exists(path))
            {
                return (path, name + ".png");
            }
        }

        return null;
    }

    /// <summary>A picture's bytes, made ready for the site's light pages (see <see cref="LightLogos"/>), and kept.</summary>
    public byte[] Bytes(string path) => this.prepared.GetOrAdd(path, file => LightLogos.ForLightPage(System.IO.File.ReadAllBytes(file)));

    [GeneratedRegex("[^A-Z0-9]")]
    private static partial Regex Punctuation();

    [GeneratedRegex("^[A-Z0-9.\\-]{1,24}$")]
    private static partial Regex SafeName();
}
