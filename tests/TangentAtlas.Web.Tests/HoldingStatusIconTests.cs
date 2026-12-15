// <copyright file="HoldingStatusIconTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TangentAtlas.Web.Components.Shared;
using TangentAtlas.Web.Ledger;

/// <summary>
/// Founder, December 14: a holding is out of sync from the moment its trade is decided until it fills.  A trade at the broker
/// shows the same sync symbol as one waiting for the run (no blue disc with an arrow); only its label says where it is.
/// </summary>
public class HoldingStatusIconTests
{
    [Fact]
    public async Task ATradeAtTheBrokerShowsTheSyncSymbolWithItsOwnLabel()
    {
        var waiting = await RenderAsync(HoldingStatus.OutOfBalance);
        var atBroker = await RenderAsync(HoldingStatus.Executing);

        Assert.Contains("ta-holding-status-out-of-balance", atBroker);
        Assert.Contains("ta-holding-status-sync", atBroker);
        Assert.DoesNotContain("ta-holding-status-executing", atBroker);
        Assert.DoesNotContain("<circle", atBroker);   // no disc
        Assert.Contains("aria-label=\"Out of sync: its order is at the broker\"", atBroker);
        Assert.Contains("aria-label=\"Out of sync: trades at the next run\"", waiting);

        // The same drawing; only the words differ.
        Assert.Equal(
            waiting.Replace("trades at the next run", "its order is at the broker", StringComparison.Ordinal),
            atBroker);
    }

    private static async Task<string> RenderAsync(HoldingStatus status)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<HoldingStatusIcon>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(HoldingStatusIcon.Status)] = status }));
            return output.ToHtmlString();
        });
    }
}
