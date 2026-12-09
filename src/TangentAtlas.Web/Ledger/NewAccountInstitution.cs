// <copyright file="NewAccountInstitution.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>Where a new account can be, as a tile on the New account page: the Play Money broker, or one to link later.</summary>
/// <param name="Key">Its key in the page's address ("play-money", "schwab").</param>
/// <param name="Name">Its name on the tile.</param>
/// <param name="Ticker">Its parent company's ticker, for its logo from the picture library; null where it has none.</param>
/// <param name="Caption">A line under its name.</param>
/// <param name="IsAvailable">Whether an account can be opened there now (Play Money); the others come with linking.</param>
public sealed record NewAccountInstitution(string Key, string Name, string? Ticker, string Caption, bool IsAvailable);
