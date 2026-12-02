// <copyright file="LightLogoTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Pictures;

public class LightLogoTests
{
    [Fact]
    public void AWhiteLogoIsDrawnInDarkInkAndKeepsItsTransparency()
    {
        var shown = LightLogos.Decode(LightLogos.ForLightPage(Logo((255, 255, 255, 255), (250, 250, 250, 90), (0, 0, 0, 0))))!;

        Assert.Equal(new byte[] { 31, 42, 42, 255, 31, 42, 42, 90, 0, 0, 0, 0 }, shown.Rgba);
    }

    [Fact]
    public void ALogoInColourIsLeftAsItIs()
    {
        var png = Logo((244, 78, 36, 255), (255, 255, 255, 255), (0, 120, 212, 255));

        Assert.Same(png, LightLogos.ForLightPage(png));
    }

    [Fact]
    public void WhatIsNotAPngIsServedUnchanged()
    {
        byte[] bytes = [1, 2, 3];

        Assert.Same(bytes, LightLogos.ForLightPage(bytes));
    }

    private static byte[] Logo(params (byte R, byte G, byte B, byte A)[] pixels) =>
        LightLogos.Encode(new LightLogos.Image(pixels.Length, 1, pixels.SelectMany(p => new[] { p.R, p.G, p.B, p.A }).ToArray()));
}
