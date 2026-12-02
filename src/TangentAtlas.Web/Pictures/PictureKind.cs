// <copyright file="PictureKind.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Pictures;

/// <summary>What a picture shows, and the folder it is kept in.</summary>
public enum PictureKind
{
    /// <summary>A company or fund, by ticker.</summary>
    Ticker,

    /// <summary>A currency, by its ISO code: its country's flag.</summary>
    Currency,

    /// <summary>A cryptocurrency, by its symbol.</summary>
    Crypto,
}
