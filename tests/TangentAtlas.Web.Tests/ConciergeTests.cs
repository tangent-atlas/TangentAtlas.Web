// <copyright file="ConciergeTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Text.Json;
using Anthropic;
using Microsoft.Extensions.Logging.Abstractions;
using TangentAtlas.Web.Concierge;
using TangentAtlas.Web.Ledger;

/// <summary>The concierge: what it sends, what it may do, and what happens when it can't answer.  Anthropic is a stand-in.</summary>
public sealed class ConciergeTests : IDisposable
{
    private readonly StandInAnthropic anthropic = new();
    private readonly HttpClient http;
    private readonly List<DialRequest> dials = [];

    public ConciergeTests() => this.http = new HttpClient(this.anthropic);

    public void Dispose()
    {
        this.http.Dispose();
        this.anthropic.Dispose();
    }

    [Fact]
    public async Task ItAnswersAndRemembersTheConversation()
    {
        var chat = this.Chat();
        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("It's your own index."));
        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("Up to 100."));
        await this.AskAsync(chat, "What is a personal index?");
        await this.AskAsync(chat, "How many companies?");

        Assert.Equal(["What is a personal index?", "It's your own index.", "How many companies?", "Up to 100."], chat.Lines.Select(line => line.Text));
        Assert.Null(chat.Writing);
        using var second = JsonDocument.Parse(this.anthropic.Asked[1]);
        Assert.Equal(["user", "assistant", "user"], second.RootElement.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("role").GetString()));
        Assert.Equal("claude-opus-5-6", second.RootElement.GetProperty("model").GetString());
        Assert.DoesNotContain("the-person", this.anthropic.Asked[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItSetsTheDialsThePersonNamed()
    {
        var chat = this.Chat();
        this.anthropic.Answers.Enqueue(StandInAnthropic.Sets(new { companies = 20, volatility_percent = 18 }));
        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("Done. Press Commit Changes."));
        await this.AskAsync(chat, "20 companies at 18%");

        Assert.Equal(new DialRequest(20, 18, null), Assert.Single(this.dials));
        Assert.Equal("Done. Press Commit Changes.", chat.Lines[^1].Text);
        Assert.Contains("tool_result", this.anthropic.Asked[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItCannotTurnADialPastItsEnd()
    {
        var chat = this.Chat();
        this.anthropic.Answers.Enqueue(StandInAnthropic.Sets(new { companies = 5000 }));
        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("The most is 100."));
        await this.AskAsync(chat, "5000 companies");

        Assert.Empty(this.dials);
        Assert.Contains("Not set", this.anthropic.Asked[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedOrDeclinedAnswerLeavesTheConversationAsItWas(bool declined)
    {
        var chat = this.Chat();
        if (declined)
        {
            this.anthropic.Answers.Enqueue(StandInAnthropic.Says("Part of", "refusal"));
        }

        await this.AskAsync(chat, "First");
        Assert.StartsWith("I can't", chat.Lines[^1].Text, StringComparison.Ordinal);

        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("Hello."));
        await this.AskAsync(chat, "Second");
        using var next = JsonDocument.Parse(this.anthropic.Asked[^1]);
        Assert.Equal(1, next.RootElement.GetProperty("messages").GetArrayLength());
        Assert.Equal("Hello.", chat.Lines[^1].Text);
    }

    [Fact]
    public async Task ItStopsAtTheDaysLimits()
    {
        var chat = this.Chat(new ConciergeOptions { PersonDailyLimit = 1 });
        this.anthropic.Answers.Enqueue(StandInAnthropic.Says("Hello."));
        await this.AskAsync(chat, "One");
        await this.AskAsync(chat, "Two");

        Assert.Single(this.anthropic.Asked);
        Assert.Contains("tomorrow", chat.Lines[^1].Text, StringComparison.Ordinal);

        var everyone = new ConciergeAllowance(new ConciergeOptions { SiteDailyLimit = 2 }, TimeProvider.System);
        Assert.Equal([true, true, false], new[] { "a", "b", "c" }.Select(everyone.TryTake));
    }

    [Fact]
    public void TheDialsAreKeptUncommittedForThePageToShow()
    {
        var drafts = new PortfolioDrafts();
        var portfolio = new PortfolioView(Guid.NewGuid(), "My portfolio", 0m, [], null, 0m, [], [], false, [], null, false, []);
        drafts.Turn(portfolio, 20, null, null);
        drafts.Turn(portfolio, null, 18m, Management.QualityIndexCode);

        var kept = drafts.Find(portfolio.PortfolioId)!;
        Assert.Equal((ManagedAs.PersonalIndex, 20, 18m, Management.QualityIndexCode), (kept.Mode, kept.Companies, kept.Risk, kept.IndexCode));
    }

    [Theory]
    [InlineData(0, 0, "Size", true)]
    [InlineData(100, 30, "quality", true)]
    [InlineData(101, null, null, false)]
    [InlineData(null, 31, null, false)]
    [InlineData(null, null, "Momentum", false)]
    [InlineData(null, null, null, false)]
    public void OnlySettingsTheDialsHaveAreTaken(int? companies, int? volatility, string? rankedBy, bool isValid) =>
        Assert.Equal(isValid, new DialRequest(companies, volatility, rankedBy).IsValid);

    [Fact]
    public void ItIsOffWithoutAKey()
    {
        Assert.False(new ConciergeOptions().IsConfigured);
        Assert.False(new ConciergeOptions { ApiKey = "@Microsoft.KeyVault(VaultName=v;SecretName=s)" }.IsConfigured);
    }

    private ConciergeChat Chat(ConciergeOptions? options = null) => new(
        new AnthropicClient { ApiKey = "test", HttpClient = this.http, MaxRetries = 0 },
        new ConciergeAllowance(options ?? new(), TimeProvider.System),
        NullLogger<ConciergeChat>.Instance);

    private Task AskAsync(ConciergeChat chat, string message) => chat.SendAsync(
        "the-person",
        message,
        ConciergeSituation.Describe("dashboard", null),
        request =>
        {
            this.dials.Add(request);
            return Task.FromResult("Set.");
        },
        () => { },
        TestContext.Current.CancellationToken);
}
