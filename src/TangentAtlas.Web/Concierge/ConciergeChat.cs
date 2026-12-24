// <copyright file="ConciergeChat.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;

/// <summary>
/// One person's conversation with the concierge (Claude, through Anthropic's API), for as long as their tab is open.  It is
/// kept nowhere else.  The concierge has one tool, <see cref="SetDials"/>, which sets the dials on the page and saves
/// nothing: committing them is the person's.
/// </summary>
/// <param name="client">Anthropic's API.</param>
/// <param name="allowance">What may be sent today.</param>
/// <param name="logger">The log: that a call failed, never what was said.</param>
public sealed partial class ConciergeChat(AnthropicClient client, ConciergeAllowance allowance, ILogger<ConciergeChat> logger)
{
    /// <summary>The model.</summary>
    public const string Model = "claude-opus-5-6";

    /// <summary>The longest message a person can send.</summary>
    public const int MaximumLength = 1000;

    /// <summary>The tool that sets a personal index's dials on the page, uncommitted.</summary>
    public const string SetDials = "set_dials";

    /// <summary>The most calls one message can lead to: an answer, or a turn of the dials and then an answer, with room to correct one.</summary>
    private const int MaximumCalls = 4;

    /// <summary>The messages after which the model's memory of the conversation starts again, so a long one doesn't cost more and more.</summary>
    private const int MaximumTurns = 30;

    private static readonly IReadOnlyList<BetaToolUnion> Tools =
    [
        new BetaTool
        {
            Name = SetDials,
            Description = "Sets the personal index's dials on the person's portfolio page, for them to look at. Saves nothing: the person presses Commit Changes. Use it only with values the person has named; leave out what they haven't.",
            InputSchema = new InputSchema
            {
                Properties = new Dictionary<string, JsonElement>
                {
                    ["companies"] = JsonSerializer.SerializeToElement(new { type = "integer", description = "How many companies, 0 to 100." }),
                    ["volatility_percent"] = JsonSerializer.SerializeToElement(new { type = "integer", description = "The volatility target in percent, 0 to 30." }),
                    ["ranked_by"] = JsonSerializer.SerializeToElement(new { type = "string", @enum = new[] { "Size", "Quality" } }),
                },
                Required = [],
            },
        },
    ];

    private readonly List<BetaMessageParam> history = [];
    private readonly List<ConciergeLine> lines = [];
    private int turns;

    /// <summary>Gets what has been said.</summary>
    public IReadOnlyList<ConciergeLine> Lines => this.lines;

    /// <summary>Gets the answer being written; null when none is.</summary>
    public string? Writing { get; private set; }

    /// <summary>Gets or sets whether the panel is open; null until the person, or being new, decides.</summary>
    public bool? IsOpen { get; set; }

    /// <summary>Sends a message and writes the answer as it comes.</summary>
    /// <param name="personId">Who is asking, for their allowance only: it isn't sent.</param>
    /// <param name="message">What they said.</param>
    /// <param name="situation">What the concierge should know of where they are.</param>
    /// <param name="setDials">Sets the dials, and says what came of it.</param>
    /// <param name="changed">Called as the answer grows.</param>
    /// <param name="cancellationToken">Stops it, when the person leaves.</param>
    public async Task SendAsync(
        string personId,
        string message,
        string situation,
        Func<DialRequest, Task<string>> setDials,
        Action changed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(setDials);
        ArgumentNullException.ThrowIfNull(changed);
        var asked = message.Trim();
        if (asked.Length == 0 || this.Writing is not null)
        {
            return;
        }

        asked = asked.Length > MaximumLength ? asked[..MaximumLength] : asked;
        this.lines.Add(new ConciergeLine(true, asked));
        if (!allowance.TryTake(personId))
        {
            this.lines.Add(new ConciergeLine(false, "That's all the questions I can take today. I'll be back tomorrow."));
            return;
        }

        if (++this.turns > MaximumTurns)
        {
            this.turns = 1;
            this.history.Clear();
        }

        // The conversation is only ever added to, or put back as it was when an answer fails: the model's own reasoning in it
        // is valid only after exactly what came before it.
        var before = this.history.Count;
        this.Writing = string.Empty;
        changed();
        try
        {
            this.history.Add(new BetaUserMessageParam { Content = $"{situation}\n\n{asked}" });
            if (!await this.AnswerAsync(setDials, changed, cancellationToken))
            {
                this.history.RemoveRange(before, this.history.Count - before);
                this.Writing = "I can't help with that one. Is there something about Tangent Atlas I can explain?";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            this.history.RemoveRange(before, this.history.Count - before);
        }
        catch (Exception exception) when (exception is AnthropicException or HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            LogFailed(logger, exception);
            this.history.RemoveRange(before, this.history.Count - before);
            this.Writing = "I can't answer just now. Please try again in a minute.";
        }
        finally
        {
            if (this.Writing is { Length: > 0 } said)
            {
                this.lines.Add(new ConciergeLine(false, said.Trim()));
            }

            this.Writing = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The concierge couldn't answer.")]
    private static partial void LogFailed(ILogger logger, Exception exception);

    private static DialRequest? Read(IReadOnlyDictionary<string, JsonElement> input)
    {
        int? Whole(string name) => input.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
        var ranking = input.TryGetValue("ranked_by", out var ranked) && ranked.ValueKind == JsonValueKind.String ? ranked.GetString() : null;
        var request = new DialRequest(Whole("companies"), Whole("volatility_percent"), ranking);
        return request.IsValid ? request : null;
    }

    /// <summary>Asks, does what the model asks for, and asks again until it has answered; false when it declines or is cut short.</summary>
    private async Task<bool> AnswerAsync(Func<DialRequest, Task<string>> setDials, Action changed, CancellationToken cancellationToken)
    {
        for (var call = 0; call < MaximumCalls; call++)
        {
            var aggregator = new BetaMessageContentAggregator();
            await foreach (var streamed in client.Beta.Messages.CreateStreaming(this.Request(), cancellationToken).CollectAsync(aggregator).WithCancellation(cancellationToken))
            {
                if (streamed.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                {
                    this.Writing += text.Text;
                    changed();
                }
            }

            var answer = aggregator.Message();
            this.history.Add(new BetaAssistantMessageParam { Content = answer.Content.Select(block => new BetaContentBlockParam(block.Json)).ToList() });
            if (answer.StopReason == "end_turn")
            {
                return this.Writing is { Length: > 0 };
            }

            if (answer.StopReason != "tool_use")
            {
                return false;
            }

            var results = new List<BetaContentBlockParam>();
            foreach (var use in answer.Content.Select(block => block.Value).OfType<BetaToolUseBlock>())
            {
                var said = use.Name == SetDials && Read(use.Input) is { } request
                    ? await setDials(request)
                    : "Not set: companies must be a whole number from 0 to 100, volatility_percent from 0 to 30, and ranked_by Size or Quality.";
                results.Add(new BetaToolResultBlockParam { ToolUseID = use.ID, Content = said });
            }

            this.history.Add(new BetaUserMessageParam { Content = results });
            if (this.Writing is { Length: > 0 })
            {
                this.Writing += "\n\n";
            }
        }

        return false;
    }

    private MessageCreateParams Request() => new()
    {
        Model = Model,
        MaxTokens = 8000,
        System = new List<BetaTextBlockParam> { new() { Text = ConciergeGuide.Text, CacheControl = new BetaCacheControlEphemeral() } },
        CacheControl = new BetaCacheControlEphemeral(),
        Tools = [.. Tools],
        OutputConfig = new BetaOutputConfig { Effort = Effort.Low },   // short answers from the guide: quick, and cheap
        Messages = [.. this.history],

        // A question declined by mistake is answered by the model Anthropic recommends instead.
        Betas = ["server-side-fallback-2026-07-01"],
        Fallbacks = new Default(),
    };
}
