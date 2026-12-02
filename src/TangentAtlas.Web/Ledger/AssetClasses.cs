// <copyright file="AssetClasses.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// The major asset classes the pages group holdings by: the dashboard's bar and the portfolio page's tiles.  Funds are a
/// class of their own, not counted as stocks (founder, November 27): an ETF is the competition, so it is shown as one.
/// </summary>
public enum AssetClass
{
    /// <summary>Currencies: dollars, Play Money, and any other.</summary>
    Cash,

    /// <summary>Companies' shares.</summary>
    Stocks,

    /// <summary>Exchange-traded funds, mutual funds and the like.</summary>
    Funds,

    /// <summary>Bonds and notes.</summary>
    Bonds,

    /// <summary>Coins and tokens.</summary>
    Crypto,

    /// <summary>Options.</summary>
    Options,

    /// <summary>Futures.</summary>
    Futures,
}

/// <summary>What each asset class is called, its colour, and the orders the pages show them in.</summary>
public static class AssetClasses
{
    /// <summary>The portfolio page's order: cash first, then what it is invested in (founder, November 27).</summary>
    public static readonly IReadOnlyList<AssetClass> WorkspaceOrder =
        [AssetClass.Cash, AssetClass.Stocks, AssetClass.Funds, AssetClass.Bonds, AssetClass.Crypto, AssetClass.Options, AssetClass.Futures];

    /// <summary>The dashboard bar's order: what it is invested in, then cash.</summary>
    public static readonly IReadOnlyList<AssetClass> BarOrder =
        [AssetClass.Stocks, AssetClass.Funds, AssetClass.Bonds, AssetClass.Crypto, AssetClass.Options, AssetClass.Futures, AssetClass.Cash];

    /// <summary>The class of a kind of asset, as the ledger keeps it.</summary>
    public static AssetClass Of(AssetType type) => type switch
    {
        AssetType.Cash => AssetClass.Cash,
        AssetType.Equity => AssetClass.Stocks,
        AssetType.Fund => AssetClass.Funds,
        AssetType.FixedIncome => AssetClass.Bonds,
        AssetType.Crypto => AssetClass.Crypto,
        AssetType.Option => AssetClass.Options,
        AssetType.Future => AssetClass.Futures,
        _ => AssetClass.Stocks,
    };

    /// <summary>What the pages call a class.</summary>
    public static string Label(AssetClass assetClass) => assetClass.ToString();

    /// <summary>What one holding of a class is called: "Stock", "Fund".</summary>
    public static string Singular(AssetClass assetClass) => assetClass switch
    {
        AssetClass.Cash => "Cash",
        AssetClass.Stocks => "Stock",
        AssetClass.Funds => "Fund",
        AssetClass.Bonds => "Bond",
        AssetClass.Crypto => "Crypto",
        AssetClass.Options => "Option",
        _ => "Future",
    };

    /// <summary>Its colour, as a CSS class (app.css, <c>.ta-class-…</c>).</summary>
    public static string CssClass(AssetClass assetClass) => "ta-class-" + assetClass.ToString().ToLowerInvariant();
}
