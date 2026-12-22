// <copyright file="BoardFigures.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Community;

using System.Globalization;

/// <summary>How the leaderboard writes its figures: two hyphens where there is no number (founder, December 22).</summary>
public static class BoardFigures
{
    /// <summary>What is shown for a figure that can't be measured.</summary>
    public const string None = "--";

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    /// <summary>A place: "4".</summary>
    public static string Rank(int? rank) => rank?.ToString(English) ?? None;

    /// <summary>A score: "2.08", "−0.88".</summary>
    public static string Score(decimal? score) => score is { } number ? Signed(Math.Round(number, 2, MidpointRounding.AwayFromZero), "0.00") : None;

    /// <summary>A return, which always says which way it went: "+2.4%", "−1.4%", "0.0%".</summary>
    public static string Return(decimal? value) => Tenth(value) is { } number ? (number > 0 ? "+" : string.Empty) + Signed(number, "0.0") + "%" : None;

    /// <summary>A volatility: "12.6%".</summary>
    public static string Volatility(decimal? value) => Tenth(value) is { } number ? Signed(number, "0.0") + "%" : None;

    /// <summary>A worst fall, which is a loss: "−1.6%"; "0.0%" for none.</summary>
    public static string WorstDrop(decimal? value) => Volatility(-value);

    /// <summary>A place in words: "4th".</summary>
    public static string Ordinal(int rank) => rank.ToString(English) + (rank % 100 is 11 or 12 or 13 ? "th" : (rank % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    // Rounded first, so a loss too small to show isn't written as minus nothing.
    private static decimal? Tenth(decimal? fraction) => fraction is { } number ? Math.Round(number * 100m, 1, MidpointRounding.AwayFromZero) : null;

    private static string Signed(decimal number, string format) => (number < 0 ? "−" : string.Empty) + Math.Abs(number).ToString(format, English);
}
