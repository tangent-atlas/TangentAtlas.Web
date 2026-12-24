// <copyright file="StandInAnthropic.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>A stand-in for Anthropic's API: it streams the answers a test gives it, in order, and keeps what it was asked.</summary>
public sealed class StandInAnthropic : HttpMessageHandler
{
    /// <summary>Gets the answers to give, each a whole response; with none left, the API is down.</summary>
    public Queue<string> Answers { get; } = [];

    /// <summary>Gets each request's body.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>An answer in words.</summary>
    public static string Says(string text, string stop = "end_turn") =>
        Stream(stop, new { type = "text", text = string.Empty }, new { type = "text_delta", text });

    /// <summary>An answer that asks for the dials to be set.</summary>
    public static string Sets(object dials)
    {
        var block = new { type = "tool_use", id = "toolu_1", name = "set_dials", input = new { }, caller = new { type = "direct" } };
        return Stream("tool_use", block, new { type = "input_json_delta", partial_json = JsonSerializer.Serialize(dials) });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        this.Asked.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
        return this.Answers.TryDequeue(out var answer)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "text/event-stream") }
            : new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"type\":\"error\",\"error\":{\"type\":\"invalid_request_error\",\"message\":\"No.\"}}", Encoding.UTF8, "application/json") };
    }

    private static string Stream(string stop, object block, object delta)
    {
        var usage = new { input_tokens = 10, output_tokens = 1 };
        var message = new { id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-6", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage };
        return Event("message_start", new { type = "message_start", message })
            + Event("content_block_start", new { type = "content_block_start", index = 0, content_block = block })
            + Event("content_block_delta", new { type = "content_block_delta", index = 0, delta })
            + Event("content_block_stop", new { type = "content_block_stop", index = 0 })
            + Event("message_delta", new { type = "message_delta", delta = new { stop_reason = stop, stop_sequence = (string?)null }, usage = new { output_tokens = 5 } })
            + Event("message_stop", new { type = "message_stop" });
    }

    private static string Event(string name, object data) => $"event: {name}\ndata: {JsonSerializer.Serialize(data)}\n\n";
}
