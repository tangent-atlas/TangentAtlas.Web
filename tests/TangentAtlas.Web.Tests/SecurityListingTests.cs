// <copyright file="SecurityListingTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>The Securities card's matches (stock-picker-design.md): the household's securities carry the list's name and exchange.  Made-up securities only.</summary>
public class SecurityListingTests
{
    [Fact]
    public void TheHouseholdsSecuritiesTakeTheListsNameAndExchange()
    {
        SecurityChoice[] household = [new("MSFT", "MSFT", AssetClass.Stocks, "USD", null, 561_000m)];
        SecurityChoice[] listed =
        [
            new("MSFT", "Microsoft Corporation", AssetClass.Stocks, "USD", Exchange: "NASDAQ"),
            new("SMH", "VanEck Semiconductor ETF", AssetClass.Funds, "USD", Exchange: "NASDAQ"),
        ];

        var merged = SecuritySearch.Merge(household, listed);

        Assert.Equal(("Microsoft Corporation", "NASDAQ", 561_000m), (merged[0].Name, merged[0].Exchange, merged[0].Size));
        Assert.Equal(["SMH"], SecuritySearch.Find("semi", merged, SecuritySearch.MostListed).Select(choice => choice.Symbol));
        Assert.Empty(SecuritySearch.Find(" ", merged, SecuritySearch.MostListed));   // nothing typed, nothing listed
    }

    [Fact]
    public void ACurrencyAndAFundWithItsCodeAreTwoSecurities()
    {
        SecurityChoice dollar = new("USD", "US Dollar", AssetClass.Cash, "USD");
        SecurityChoice fund = new("USD", "ProShares Ultra Semiconductors", AssetClass.Funds, "USD", Exchange: "NYSE ARCA");

        var found = SecuritySearch.Find("usd", SecuritySearch.Merge([dollar], [fund], new Dictionary<string, string> { ["USD"] = fund.Name }), SecuritySearch.MostListed);

        Assert.Equal(["ProShares Ultra Semiconductors", "US Dollar"], found.Select(choice => choice.Name).Order(StringComparer.Ordinal));
        Assert.NotEqual(Workspace.KeyOf(dollar), Workspace.KeyOf(fund));
    }
}
