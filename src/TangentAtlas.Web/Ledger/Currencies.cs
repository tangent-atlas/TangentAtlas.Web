// <copyright file="Currencies.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;

/// <summary>
/// Currencies, as the pages show them (<c>currency-design.md</c>).  The design is currency-agnostic: Play Money (PMD) is a
/// currency exactly like the dollar.  Dollars and Play Money are both written with the dollar sign ($1,006,500): Play Money
/// is a million free dollars to play with, and the portfolio's base currency (shown beside its values) says which it is.
/// Every other currency is written as the amount and its code (1,006,500 EUR), so no symbol is ever guessed.
/// </summary>
public static class Currencies
{
    /// <summary>The US dollar: the base currency of a portfolio that hasn't chosen one.</summary>
    public const string Dollar = "USD";

    /// <summary>Play Money: the Play Money broker's currency.</summary>
    public const string PlayMoney = "PMD";

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Whether a currency is written with the dollar sign: the dollar and Play Money.</summary>
    /// <param name="currency">The currency.</param>
    public static bool UsesDollarSign(string currency) => currency is Dollar or PlayMoney;

    /// <summary>A currency's symbol where a ticker would go: "$" for dollars and Play Money, else its code.</summary>
    public static string Symbol(string currency) => UsesDollarSign(currency) ? "$" : currency;

    /// <summary>An amount in a currency: "$1,006,500" in dollars or Play Money, "1,006,500 EUR" in any other; a dash for none.</summary>
    /// <param name="value">The amount; null when there is none (no price, or no rate).</param>
    /// <param name="currency">Its currency.</param>
    /// <param name="places">Decimal places: 0 or 2.</param>
    public static string Format(decimal? value, string currency, int places = 0)
    {
        if (value is not { } amount)
        {
            return "—";
        }

        return UsesDollarSign(currency)
            ? amount.ToString(places == 0 ? "C0" : "C2", English)
            : $"{amount.ToString(places == 0 ? "#,0" : "#,0.00", English)} {currency}";
    }

    /// <summary>An amount, short, for a card: $830k (dollars or Play Money), 1,054k EUR; under 10,000 in full.</summary>
    public static string Abbreviate(decimal? value, string currency)
    {
        if (value is not { } amount)
        {
            return "—";
        }

        if (Math.Abs(amount) < 10_000m)
        {
            return Format(amount, currency);
        }

        var thousands = (amount / 1000m).ToString("#,0", English) + "k";
        return UsesDollarSign(currency) ? (amount < 0m ? "-$" + thousands.TrimStart('-') : "$" + thousands) : $"{thousands} {currency}";
    }

    /// <summary>
    /// A currency's name and code, as currencies are named (ISO 4217's names, singular): "US Dollar (USD)", "Play Money
    /// Dollar (PMD)".  Play Money's names all start "Play Money": the Play Money Dollar, the Play Money Brokerage, a Play
    /// Money account; the securities keep their own names (founder, November 26).
    /// </summary>
    public static string Name(string currency) => currency switch
    {
        Dollar => "US Dollar (USD)",
        PlayMoney => "Play Money Dollar (PMD)",
        "CAD" => "Canadian Dollar (CAD)",
        "GBP" => "Pound Sterling (GBP)",
        "EUR" => "Euro (EUR)",
        _ => currency,
    };
}
