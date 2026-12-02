// <copyright file="RepeatedProblemsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>A repeating problem is one line in the log: logged the first time, then once an hour, and its end said once.</summary>
public class RepeatedProblemsTests
{
    [Fact]
    public void AnOutageIsOneLineAndItsEndAnother()
    {
        var clock = new Clock(new DateTimeOffset(2026, 11, 29, 18, 0, 0, TimeSpan.Zero));
        var problems = new RepeatedProblems(clock);

        Assert.True(problems.ShouldLog("ledger"));
        Assert.False(problems.ShouldLog("ledger"));     // every person, every retry after: held back
        clock.Now += TimeSpan.FromHours(1);
        Assert.True(problems.ShouldLog("ledger"));      // an hour on: a reminder
        Assert.True(problems.Cleared("ledger"));        // it answers: said once
        Assert.False(problems.Cleared("ledger"));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
