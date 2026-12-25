// <copyright file="LeaderboardTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Community;
using TangentAtlas.Web.Ledger;

/// <summary>The leaderboard, a portfolio's publish switch, and what the ledger's refusals say to them.</summary>
public sealed class LeaderboardTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private const string Joe10 = "4a6f6531-3020-7061-7065-7200000000a2";
    private const string Heron = """{"profileId":"10000000-0000-0000-0000-000000000001","avatarId":"20000000-0000-0000-0000-000000000002","displayName":"Green <Heron>","rank":1,"moved":2,"sharpeRatio":2.084,"totalReturn":0.0241,"volatility":0.126,"maximumDrawdown":0.0161,"days":23}""";
    private const string Kite = """{"profileId":"30000000-0000-0000-0000-000000000003","avatarId":null,"displayName":"Paper Kite","rank":null,"moved":null,"sharpeRatio":null,"totalReturn":null,"volatility":null,"maximumDrawdown":null,"days":0}""";

    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "test"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheBoardShowsEveryFigureAndTwoHyphensWhereThereIsNone()
    {
        factory.Ledger.Community["leaderboard?page=1"] = $$"""{"date":"2026-12-21","count":2,"rows":[{{Heron}},{{Kite}}],"yours":{{Kite}}}""";
        var page = await this.PageAsync("/leaderboard");

        foreach (var shown in new[] { "Green &lt;Heron&gt;", "2.08", "+2.4%", "12.6%", "−1.6%", "avatars/20000000-0000-0000-0000-000000000002.png", "Up 2 since last week", "Monday, December 21, 2026" })
        {
            Assert.Contains(shown, page, StringComparison.Ordinal);
        }

        Assert.Contains(">--</td>", page, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "class=\"ta-board-yours\""));
        Assert.DoesNotContain(">You<", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<tfoot", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Next</a>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task YourOwnRowFollowsAPageItIsNotOn()
    {
        factory.Ledger.Community["leaderboard?page=2"] = $$"""{"date":"2026-12-21","count":101,"rows":[{{Heron}}],"yours":{{Kite}}}""";
        var page = await this.PageAsync("/leaderboard?page=2");
        Assert.Contains("Paper Kite", page[page.IndexOf("<tfoot", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("Page 2 of 2", page, StringComparison.Ordinal);
        Assert.Contains("Previous</a>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Next</a>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALedgerWithoutALeaderboardSaysSo()
    {
        Assert.Contains("The ledger has no leaderboard yet.", await this.PageAsync("/leaderboard?page=9"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SomeoneWhoPublishedWithoutANameIsAskedForOne()
    {
        factory.Ledger.Community["leaderboard?page=3"] = $$"""{"date":"2026-12-21","count":1,"rows":[{{Heron}}],"yours":null}""";
        factory.Ledger.Community["me/leaderboard-entry"] = $$"""{"tenantId":"{{Guid.NewGuid()}}","portfolioId":"{{Joe10}}","publishedAt":"2026-12-22T15:00:00Z"}""";
        try
        {
            Assert.Contains("Choose a display name", await this.PageAsync("/leaderboard?page=3"), StringComparison.Ordinal);
            factory.Ledger.Community["me/profile"] = """{"profileId":"30000000-0000-0000-0000-000000000003","displayName":"Paper Kite","avatarId":null}""";
            Assert.DoesNotContain("Choose a display name", await this.PageAsync("/leaderboard?page=3"), StringComparison.Ordinal);
        }
        finally
        {
            factory.Ledger.Community.Remove("me/leaderboard-entry");
            factory.Ledger.Community.Remove("me/profile");
        }
    }

    [Fact]
    public async Task APortfoliosSettingsHaveThePublishSwitch()
    {
        var page = await this.PageAsync($"/portfolios/{Joe10}/settings");
        Assert.Contains("role=\"switch\"", page, StringComparison.Ordinal);
        Assert.Contains("Publish to leaderboard", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheMenusNameTheLeaderboard()
    {
        Assert.Contains(">Leaderboard</a>", await this.PageAsync("/your-plan"), StringComparison.Ordinal);
        Assert.Contains("<span class=\"ta-rail-text\">Leaderboard</span>", await this.PageAsync("/dashboard"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalInTheLedgersWordsReachesThePersonAndAnyOtherDoesNot()
    {
        var client = factory.Services.GetRequiredService<CommunityClient>();
        factory.Ledger.OnCommunityChange = _ => Answer(HttpStatusCode.Conflict, """{"title":"Conflict","detail":"That name is taken."}""");
        Assert.Equal("That name is taken.", (await Assert.ThrowsAsync<LedgerWriteException>(() => client.PublishAsync(Person, Guid.NewGuid(), Guid.NewGuid(), Token))).Message);

        factory.Ledger.OnCommunityChange = _ => Answer(HttpStatusCode.InternalServerError, """{"detail":"SqlException"}""");
        Assert.Equal("It wasn't published.", (await Assert.ThrowsAsync<LedgerWriteException>(() => client.PublishAsync(Person, Guid.NewGuid(), Guid.NewGuid(), Token))).Message);
    }

    [Fact]
    public async Task PicturesAreOnlyForPeopleSignedIn()
    {
        using var site = new LedgerSiteFactory();
        using var stranger = site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        using var answer = await stranger.GetAsync($"/avatars/{Guid.NewGuid()}.png", Token);
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);

        using var member = this.Client();
        using var missing = await member.GetAsync($"/avatars/{Guid.NewGuid()}.png", Token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData(null, "--", "--", "--")]
    [InlineData(0.0, "0.00", "0.0%", "0.0%")]
    [InlineData(-0.0004, "0.00", "0.0%", "0.0%")]
    [InlineData(-0.0141, "−0.01", "−1.4%", "1.4%")]
    [InlineData(0.0241, "0.02", "+2.4%", "−2.4%")]
    public void FiguresAreWrittenAsTheyAre(double? value, string score, string total, string drop)
    {
        var number = (decimal?)value;
        Assert.Equal((score, total, drop), (BoardFigures.Score(number), BoardFigures.Return(number), BoardFigures.WorstDrop(number)));
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/problem+json") };

    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private async Task<string> PageAsync(string path)
    {
        using var client = this.Client();
        return System.Text.RegularExpressions.Regex.Replace(await client.GetStringAsync(path, Token), "&#x([0-9A-F]+);", match => char.ConvertFromUtf32(Convert.ToInt32(match.Groups[1].Value, 16)));
    }
}
