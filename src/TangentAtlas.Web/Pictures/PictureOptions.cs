// <copyright file="PictureOptions.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Pictures;

/// <summary>
/// Where the pictures that identify things come from: a folder of PNG files named by what they show, in the layout of
/// the NVSTly icon set (github.com/nvstly/icons): ticker_icons\AAPL.png, forex_icons\USD.png, crypto_icons\BTC.png.  The
/// pictures are not part of this repository: they are third-party logos, served from the folder they were downloaded to.
/// </summary>
public sealed class PictureOptions
{
    public const string SectionName = "Pictures";

    /// <summary>
    /// Gets or sets the folder (default: the site's own pictures folder, where the release copies the icon set; else the set's clone
    /// under the developer's repos, nvstly\icons or icons).
    /// </summary>
    public string? Path { get; set; }
}
