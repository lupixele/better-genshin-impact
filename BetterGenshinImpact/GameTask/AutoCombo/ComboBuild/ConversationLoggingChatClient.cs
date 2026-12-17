using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Decorator: record the complete conversation with LLM by turn (new content sent to LLM ↔ replies sent by LLM),
/// Used to observe the intermediate rounds of FunctionInvokingChatClient.
/// It must be placed inside the FunctionInvokingChatClient, so that every request in the tool call loop will pass through here.
/// </summary>
internal class ConversationLoggingChatClient(IChatClient innerClient, ILogger logger) : DelegatingChatClient(innerClient)
{
    private int _round;

    /// <summary>The number of messages requested in the previous round, used to record only the newly sent content in each round</summary>
    private int _previousRequestCount;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var round = Interlocked.Increment(ref _round);
        logger.LogInformation("── Round {Round} · Issued to LLM ──\n{Messages}", round, FormatRequestDelta(messages));

        var response = await InnerClient.GetResponseAsync(messages, options, cancellationToken);

        logger.LogInformation("── Round {Round} · LLM issued (FinishReason: {FinishReason})──\n{Messages}", round, response.FinishReason?.Value ?? "none", FormatMessages(response.Messages));
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // This task does not use streaming, direct transparent transmission
        await foreach (var update in InnerClient.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            yield return update;
        }
    }

    /// <summary>
    /// FunctionInvokingChatClient appends a message at the end of the previous round of history in each round (the prefix remains unchanged), and only formats the new part of this round;
    /// The assistant message (tool call) has been recorded in the previous round of "LLM issued" and will be skipped to avoid duplication.
    /// </summary>
    private string FormatRequestDelta(IEnumerable<ChatMessage> messages)
    {
        var requestMessages = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();
        var startIndex = requestMessages.Count > _previousRequestCount ? _previousRequestCount : 0;
        _previousRequestCount = requestMessages.Count;

        var sb = new StringBuilder();
        for (var i = startIndex; i < requestMessages.Count; i++)
        {
            var message = requestMessages[i];
            if (startIndex > 0 && message.Role == ChatRole.Assistant)
            {
                continue;
            }
            sb.AppendLine($"[{message.Role}] {FormatContents(message)}");
        }
        return sb.ToString();
    }

    private static string FormatMessages(IEnumerable<ChatMessage> messages)
    {
        var sb = new StringBuilder();
        foreach (var message in messages)
        {
            sb.AppendLine($"[{message.Role}] {FormatContents(message)}");
        }
        return sb.ToString();
    }

    private static string FormatContents(ChatMessage message)
    {
        var parts = message.Contents.Select(content => content switch
        {
            TextReasoningContent reasoning => $"[reasoning_content] {reasoning.Text}",
            TextContent text => text.Text,
            FunctionCallContent call => $"Call tool{call.Name}({string.Join(", ", call.Arguments?.Select(kv => $"{kv.Key}={kv.Value}") ?? [])})",
            FunctionResultContent result => $"Tool results: {result.Result}",
            _ => content.ToString() ?? string.Empty,
        });
        return string.Join(" ", parts.Where(p => !string.IsNullOrEmpty(p)));
    }
}
