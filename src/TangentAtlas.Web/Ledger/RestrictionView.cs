// <copyright file="RestrictionView.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A restriction on a portfolio: a security it won't hold (founder, November 27), by ticker or currency code, in any currency.
/// One a parent set is a hard no here: only the portfolio that set it can lift it.
/// </summary>
/// <param name="Scheme">What the code is: a ticker, or a currency's code.</param>
/// <param name="Code">The ticker or code.</param>
/// <param name="SetById">The portfolio that set it.</param>
/// <param name="SetBy">That portfolio's name (the household's: "Household").</param>
/// <param name="IsInherited">Whether a parent set it.</param>
public sealed record RestrictionView(string Scheme, string Code, Guid SetById, string SetBy, bool IsInherited);
