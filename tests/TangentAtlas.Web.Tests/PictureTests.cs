// <copyright file="PictureTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Pictures;

public sealed class PictureTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("pictures-").FullName;

    public PictureTests()
    {
        foreach (var (kind, name) in new[] { ("ticker_icons", "AAPL"), ("ticker_icons", "BRKB"), ("forex_icons", "USD") })
        {
            Directory.CreateDirectory(Path.Combine(this.folder, kind));
            File.WriteAllBytes(Path.Combine(this.folder, kind, name + ".png"), [0x89, 0x50, 0x4E, 0x47]);
        }
    }

    private PictureLibrary Library => new(new PictureOptions { Path = this.folder });

    [Theory]
    [InlineData(PictureKind.Ticker, "aapl", "/pictures/ticker/AAPL.png")]
    [InlineData(PictureKind.Ticker, "BRK-B", "/pictures/ticker/BRKB.png")] // the icon set drops a class share's punctuation
    [InlineData(PictureKind.Ticker, "BRK.B", "/pictures/ticker/BRKB.png")]
    [InlineData(PictureKind.Currency, "USD", "/pictures/currency/USD.png")]
    [InlineData(PictureKind.Ticker, "MSFT", null)]
    [InlineData(PictureKind.Ticker, "../forex_icons/USD", null)]
    public void APictureIsFoundByItsName(PictureKind kind, string code, string? address) =>
        Assert.Equal(address, this.Library.Address(kind, code));

    [Theory]
    [InlineData(PictureKind.Ticker, "BRK-B", "BRKB")]
    [InlineData(PictureKind.Ticker, "GOOGL", "GOOG")]
    [InlineData(PictureKind.Currency, "USD", "$")]
    [InlineData(PictureKind.Ticker, "USD", "USD")] // ProShares Ultra Semiconductors, not the dollar
    [InlineData(PictureKind.Ticker, "", "?")]
    public void WithoutAPictureTheLettersStandIn(PictureKind kind, string code, string letters) =>
        Assert.Equal(letters, PictureLibrary.Letters(kind, code));

    public void Dispose() => Directory.Delete(this.folder, recursive: true);
}
