// <copyright file="DialScaleTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

public class DialScaleTests
{
    private static readonly DialScale Companies = new(5m, 100m, 1m, Logarithmic: true);
    private static readonly DialScale Risk = new(4m, 30m, 1m);
    private static readonly decimal[] Marks = [5m, 10m, 25m, 50m, 100m];

    [Fact]
    public void TheArcRunsFromSevenOClockThroughTwelveToFiveOClock()
    {
        Assert.Equal(-150, Companies.AngleOf(5m), 9);
        Assert.Equal(150, Companies.AngleOf(100m), 9);
        Assert.Equal(0, Risk.AngleOf(17m), 9);    // halfway along 4 to 30 is straight up
        Assert.Equal(-150, Companies.AngleOf(1m), 9);    // below the scale: its start
        Assert.Equal(150, Companies.AngleOf(500m), 9);   // above it: its end
    }

    [Fact]
    public void TheCompaniesScaleIsLogarithmicSoTheSmallNumbersGetMostOfTheTurn()
    {
        Assert.Equal(Math.Log(2) / Math.Log(20), Companies.FractionOf(10m), 12);
        Assert.Equal(0.5, Companies.FractionOf(Math.Round((decimal)Math.Sqrt(500), 10)), 9);   // halfway is √(5×100), about 22
        Assert.True(Companies.FractionOf(25m) > 0.5);
    }

    [Fact]
    public void EverySettingComesBackFromItsOwnPlaceOnTheArc()
    {
        for (var companies = 5m; companies <= 100m; companies++)
        {
            Assert.Equal(companies, Companies.ValueAt(Companies.FractionOf(companies)));
        }

        for (var percent = 4m; percent <= 30m; percent++)
        {
            Assert.Equal(percent, Risk.ValueAt(Risk.FractionOf(percent)));
        }
    }

    [Fact]
    public void ATurnPastEitherEndStaysAtThatEndAndLandsOnAWholeStep()
    {
        Assert.Equal(5m, Companies.ValueAt(-0.2));
        Assert.Equal(100m, Companies.ValueAt(1.7));
        Assert.Equal(5m, Companies.ValueAt(double.NaN));
        Assert.Equal(Math.Round(Companies.ValueAt(0.61), 0), Companies.ValueAt(0.61));
        Assert.Equal(25m, Companies.Snap(24.6m));
        Assert.Equal(30m, Risk.Snap(31m));
    }

    [Fact]
    public void ThereIsATickAtEverySettingAndATurnLandsOnTheNearest()
    {
        // Founder, December 2: five ticks from 0 to 5, five from 5 to 10, fifteen from 10 to 25, and so on.
        var dial = new DialScale(0m, 100m, 1m, Logarithmic: true, ZeroStop: true);
        var ticks = dial.Ticks();
        Assert.Equal(101, ticks.Count);
        Assert.Equal(5, ticks.Count(tick => tick > 0m && tick <= 5m));
        Assert.Equal(5, ticks.Count(tick => tick > 5m && tick <= 10m));
        Assert.Equal(15, ticks.Count(tick => tick > 10m && tick <= 25m));
        Assert.Equal(27, Risk.Ticks().Count);

        // Anywhere between two ticks lands on the nearer one by angle, never between.
        for (var along = 0.0; along <= 1.0; along += 0.0005)
        {
            var value = dial.ValueAt(along);
            Assert.Contains(value, ticks);
            Assert.True(ticks.All(tick => Math.Abs(dial.FractionOf(value) - along) <= Math.Abs(dial.FractionOf(tick) - along) + 1e-12));
        }
    }

    [Fact]
    public void TheCompaniesDialStartsAtZeroAndItsFirstTurnIsOne()
    {
        var dial = new DialScale(0m, 100m, 1m, Logarithmic: true, ZeroStop: true);

        Assert.Equal(0, dial.FractionOf(0m));
        Assert.Equal(DialScale.ZeroShare, dial.FractionOf(1m), 12);
        Assert.Equal(DialScale.ZeroShare + ((1 - DialScale.ZeroShare) / 2), dial.FractionOf(10m), 12);   // 10 straight up
        Assert.Equal(1, dial.FractionOf(100m), 12);
        Assert.Equal(0m, dial.ValueAt(0.01));
        Assert.Equal(1m, dial.ValueAt(0.03));
        for (var companies = 0m; companies <= 100m; companies++)
        {
            Assert.Equal(companies, dial.ValueAt(dial.FractionOf(companies)));
        }

        Assert.Equal(0m, dial.AfterKey(1m, "ArrowDown", [0m, 5m, 10m]));
        Assert.Equal(1m, dial.AfterKey(0m, "ArrowUp", [0m, 5m, 10m]));
    }

    [Fact]
    public void TheKeysStepMarkAndEnd()
    {
        Assert.Equal(11m, Companies.AfterKey(10m, "ArrowUp", Marks));
        Assert.Equal(11m, Companies.AfterKey(10m, "ArrowRight", Marks));
        Assert.Equal(9m, Companies.AfterKey(10m, "ArrowDown", Marks));
        Assert.Equal(25m, Companies.AfterKey(10m, "PageUp", Marks));
        Assert.Equal(25m, Companies.AfterKey(12m, "PageUp", Marks));
        Assert.Equal(10m, Companies.AfterKey(25m, "PageDown", Marks));
        Assert.Equal(100m, Companies.AfterKey(100m, "PageUp", Marks));
        Assert.Equal(5m, Companies.AfterKey(5m, "ArrowDown", Marks));
        Assert.Equal(5m, Companies.AfterKey(40m, "Home", Marks));
        Assert.Equal(100m, Companies.AfterKey(40m, "End", Marks));
        Assert.Equal(40m, Companies.AfterKey(40m, "a", Marks));
    }
}
