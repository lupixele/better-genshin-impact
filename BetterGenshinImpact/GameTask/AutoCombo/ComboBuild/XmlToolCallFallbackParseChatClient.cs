using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// XML tool call fallback parsing decorator: Some models will insert tool_calls in XML format into reasoning_content or text.
/// Instead of using a separate tool_calls field, FunctionInvokingChatClient thinks that the conversation has ended (no tool can be executed),
/// Subsequent builder.Build() must fail. Here, the XML tool calls are parsed out and a separate tool_calls field (FunctionCallContent) is injected for fallback parsing;
/// Those that cannot be parsed back (malformed XML or JSON and other formats) will be printed in full by reason.
/// Placed outside ConversationLoggingChatClient: the recording layer sees the original response before fallback parsing (the original XML text is retained in reasoning/text),
/// The injected FunctionCallContent is reflected in the fallback parsing alarm log of this class.
/// </summary>
internal class XmlToolCallFallbackParseChatClient(IChatClient innerClient, ILogger logger) : DelegatingChatClient(innerClient)
{
    private int _round;

    /// <summary> Matches LLM’s XML-form tool call tag </summary> stuffed in reasoning/text
    private static readonly Regex XmlToolCallPattern = new(
        @"<\s*/?\s*(tool_call|function_call|use_tool|invoke|tool|function)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Extract <tool_call>...</tool_call> Block </summary>
    private static readonly Regex ToolCallBlockPattern = new(
        @"<tool_call>\s*(?<body>.*?)\s*</tool_call>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Parses the function name in the block, supports <function=名称> and <function><name>names</name> in two forms </summary>
    private static readonly Regex FunctionNamePattern = new(
        @"<function\s*=\s*(?<name>[\w.\-]+)\s*>|<function>\s*<name>\s*(?<name>[\w.\-]+)\s*</name>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary> Parse <parameter=键> value </parameter> Parameter of the form </summary>
    private static readonly Regex ParameterPattern = new(
        @"<parameter\s*=\s*(?<key>[\w.\-]+)\s*>\s*(?<value>.*?)\s*</parameter>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Identify tool call traces in non-XML format such as JSON (such as DeepSeek-R1 writing {"name":...,"arguments":...} into the text; requiring both keys to appear at the same time to reduce misjudgments), only recording without falling back on parsing </summary>
    private static readonly Regex JsonToolCallPattern = new(
        @"\{\s*""(name|function)""\s*:(?=.*""(arguments|parameters)""\s*:)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var round = Interlocked.Increment(ref _round);
        var response = await InnerClient.GetResponseAsync(messages, options, cancellationToken);

        FallbackParseHiddenToolCalls(response, round);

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
    /// Interception detection and fallback parsing: parse out the XML tool call and inject this round of assistant messages, allowing the outer FunctionInvokingChatClient to execute the tool call normally
    /// </summary>
    private void FallbackParseHiddenToolCalls(ChatResponse response, int round)
    {
        // The loop will continue when calling a separate tool_calls field that already exists in this round. The XML hidden in the text is harmless and will be skipped.
        if (response.Messages.Any(m => m.Contents.Any(c => c is FunctionCallContent)))
        {
            return;
        }

        var fallbackCalls = new List<FunctionCallContent>();
        var unparsed = new StringBuilder();
        foreach (var message in response.Messages)
        {
            foreach (var content in message.Contents)
            {
                var text = content switch
                {
                    TextReasoningContent reasoning => reasoning.Text,
                    TextContent textContent => textContent.Text,
                    _ => null,
                };
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var countBefore = fallbackCalls.Count;
                if (XmlToolCallPattern.IsMatch(text))
                {
                    foreach (Match block in ToolCallBlockPattern.Matches(text))
                    {
                        if (TryParseXmlToolCall(block.Groups["body"].Value, round, fallbackCalls.Count, out var call))
                        {
                            fallbackCalls.Add(call);
                        }
                    }
                }

                if (fallbackCalls.Count > countBefore)
                {
                    continue;
                }

                // Unable to fall back on parsing: distinguish malformed XML from JSON and other unexpected formats, and completely record the content for easy troubleshooting
                var reason = XmlToolCallPattern.IsMatch(text)
                    ? "XML tool call cannot be parsed"
                    : JsonToolCallPattern.IsMatch(text)
                        ? "Suspected tool calls in JSON form (only fallback parsing XML is supported)"
                        : null;
                if (reason != null)
                {
                    unparsed.AppendLine($"[{message.Role} · {DescribeContent(content)} · {reason}]");
                    unparsed.AppendLine(text);
                }
            }
        }

        if (fallbackCalls.Count > 0)
        {
            var assistantMessage = response.Messages.Last(m => m.Role == ChatRole.Assistant);
            foreach (var call in fallbackCalls)
            {
                assistantMessage.Contents.Add(call);
            }
            logger.LogWarning(
                "── Round {Round} · Fallback parsing: Parse {Count} XML tool calls from the reasoning text and inject separate tool_calls fields: {Calls} ──",
                round, fallbackCalls.Count,
                string.Join("; ", fallbackCalls.Select(c => $"{c.Name}({string.Join(", ", c.Arguments?.Select(kv => $"{kv.Key}={kv.Value}") ?? [])})")));
        }
        else if (unparsed.Length > 0)
        {
            logger.LogWarning(
                "── Round {Round}· It is detected that LLM outputs an unsupported tool call format in the reasoning text (the separate tool_calls field is not used, and this round will end early)──\n{Hidden}",
                round, unparsed.ToString());
        }
    }

    /// <summary>
    /// Parse the XML content within the <tool_call> block. The function name must be in the form of an identifier to filter out false matches.
    /// </summary>
    private static bool TryParseXmlToolCall(string body, int round, int index, out FunctionCallContent call)
    {
        call = null!;
        var nameMatch = FunctionNamePattern.Match(body);
        if (!nameMatch.Success)
        {
            return false;
        }

        var name = nameMatch.Groups["name"].Value.Trim();
        if (!Regex.IsMatch(name, @"^[A-Za-z_][\w.\-]*$"))
        {
            return false;
        }

        var arguments = new Dictionary<string, object?>();
        foreach (Match parameter in ParameterPattern.Matches(body))
        {
            arguments[parameter.Groups["key"].Value.Trim()] = ParseParameterValue(parameter.Groups["value"].Value.Trim());
        }

        call = new FunctionCallContent($"fallback_{round}_{index}", name, arguments);
        return true;
    }

    /// <summary>
    /// The parameter values ​​parsed by the fallback can only be strings such as "True"/"2", and AIFunction does strong type JSON binding based on the target parameter type, so try to convert
    /// But try to use string parameters instead.
    /// </summary>
    private static object? ParseParameterValue(string value)
    {
        if (bool.TryParse(value, out var b))
        {
            return b;
        }

        if (long.TryParse(value, out var l))
        {
            return l;
        }

        if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }

        return value;
    }

    private static string DescribeContent(AIContent content) => content switch
    {
        TextReasoningContent => "reasoning_content",
        TextContent => "text",
        _ => content.GetType().Name,
    };
}
