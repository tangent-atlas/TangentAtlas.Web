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

    /// <summary>
    /// An amount, short, for a tile, a card or a summary (founder, December 11): the compact form (Unicode CLDR's short
    /// compact decimal, as browsers' <c>Intl.NumberFormat</c> writes it), always three significant digits, trailing zeros
    /// kept so every amount shows the same precision, and a scale letter: $427K, $42.7K, $1.01M, $1.00M, $1.80M, $2.35B;
    /// 1.05M EUR.  Under 1,000 in full.  Everywhere an amount is shown, columns too (founder, December 11: "572,7…" cut off
    /// in a narrow column is ambiguous); the exact amount is its hover.
    /// </summary>
    /// <param name="value">The amount; null when there is none.</param>
    /// <param name="currency">Its currency.</param>
    /// <returns>The amount, short; a dash for none.</returns>
    public static string Abbreviate(decimal? value, string currency)
    {
        if (value is not { } amount)
        {
            return "—";
        }

        if (Math.Abs(amount) < 1_000m)
        {
            return Format(amount, currency);
        }

        var text = Compact(Math.Abs(amount));
        return UsesDollarSign(currency) ? (amount < 0m ? "-$" : "$") + text : $"{(amount < 0m ? "-" : string.Empty)}{text} {currency}";
    }

    /// <summary>
    /// A number in the compact form, with no currency (a column already in the portfolio's currency, or shares): three
    /// significant digits and a scale letter, 573K, 1.05M; under 1,000 as a whole number.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <returns>It, short.</returns>
    public static string Compact(decimal value)
    {
        var size = Math.Abs(value);
        var sign = value < 0m ? "-" : string.Empty;
        if (size < 1_000m)
        {
            return sign + size.ToString("N0", English);
        }

        string[] scales = ["K", "M", "B", "T"];
        var scale = 0;
        var scaled = size / 1_000m;
        while (scaled >= 1_000m && scale < scales.Length - 1)
        {
            scaled /= 1_000m;
            scale++;
        }

        var places = scaled >= 100m ? 0 : scaled >= 10m ? 1 : 2;
        var rounded = Math.Round(scaled, places, MidpointRounding.AwayFromZero);
        if (rounded >= 1_000m && scale < scales.Length - 1)
        {
            // 999,600 rounds to 1,000K: written as the next scale, $1.00M.
            rounded = Math.Round(rounded / 1_000m, 2, MidpointRounding.AwayFromZero);
            places = 2;
            scale++;
        }
        else if (rounded >= 100m)
        {
            places = 0;   // 99.96K rounds to 100.0K: three digits, $100K
        }
        else if (rounded >= 10m)
        {
            places = Math.Min(places, 1);   // 9.996K rounds to 10.00K: $10.0K
        }

        return sign + rounded.ToString("N" + places.ToString(English), English) + scales[scale];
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
