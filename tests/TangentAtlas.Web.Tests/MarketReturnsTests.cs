// <copyright file="MarketReturnsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using TangentAtlas.Web.Ledger;

/// <summary>
/// The five-year preview's returns are kept until the next close is due, not an hour, and a personal index's few hundred
/// companies are asked of the ledger a few requests at once, with how far it has come told as it goes.
/// </summary>
public class MarketReturnsTests
{
    [Fact]
    public void ReturnsAreKeptUntilTheNextCloseIsDue()
    {
        var morning = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);   // Monday, 10:00 am in New York
        Assert.False(MarketReturns.IsDue(morning, morning.AddHours(5)));            // 3:00 pm: the day's close isn't out yet
        Assert.True(MarketReturns.IsDue(morning, morning.AddHours(7)));             // 5:00 pm: it is

        var evening = new DateTimeOffset(2026, 12, 14, 21, 50, 0, TimeSpan.Zero);  // Monday, 4:50 pm: after the close
        Assert.False(MarketReturns.IsDue(evening, evening.AddHours(15)));           // Tuesday morning: still Monday's close (an hour once dropped them)
        Assert.True(MarketReturns.IsDue(evening, evening.AddHours(23.95)));         // Tuesday, 4:47 pm: Tuesday's close

        var saturday = new DateTimeOffset(2026, 12, 19, 15, 0, 0, TimeSpan.Zero);
        Assert.False(MarketReturns.IsDue(saturday, saturday.AddHours(20)));         // no close over the weekend
        Assert.True(MarketReturns.IsDue(saturday, saturday + MarketReturns.KeepFor));   // but never more than a day
    }

    [Fact]
    public async Task AFewRequestsGoAtOnceAndTheirProgressIsTold()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var returns = new MarketReturns(TimeProvider.System);
        var atOnce = 0;
        var mostAtOnce = 0;
        var told = new List<(int Done, int Total)>();

        async Task<MarketHistoryAnswer> Fetch(IReadOnlyList<string> tickers, CancellationToken token)
        {
            var now = Interlocked.Increment(ref atOnce);
            lock (told)
            {
                mostAtOnce = Math.Max(mostAtOnce, now);
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(150), token);
                var through = new DateOnly(2026, 12, 18);
                return new MarketHistoryAnswer(
                    through.AddYears(-5),
                    through,
                    [.. tickers.Select(ticker => new MarketTickerAnswer(ticker, [new(through.AddDays(-2), 10m), new(through.AddDays(-1), 11m), new(through, 12m)], [], []))],
                    [new MarketRateAnswer(through, 0.04m)],
                    new Dictionary<string, string>());
            }
            finally
            {
                Interlocked.Decrement(ref atOnce);
            }
        }

        var wanted = Enumerable.Range(0, 70).Select(index => $"C{index}").ToArray();
        var data = await returns.GetAsync(Fetch, wanted, cancellationToken, (done, total) =>
        {
            lock (told)
            {
                told.Add((done, total));
            }
        });

        Assert.Equal(70, data.Tickers.Count);
        Assert.Empty(data.Missing);
        Assert.Equal(4, returns.Fetches);                                           // twenty at a time
        Assert.InRange(mostAtOnce, 2, MarketReturns.ConcurrentRequests);
        Assert.Equal((0, 70), told[0]);
        Assert.Equal((70, 70), told.MaxBy(item => item.Done));

        var again = await returns.GetAsync(Fetch, wanted, cancellationToken);
        Assert.Equal(4, returns.Fetches);                                           // kept: not asked again
        Assert.Same(data.Tickers["C0"], again.Tickers["C0"]);
    }
}
