using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Truncation check decorator: When LLM is truncated because the context window is exhausted or the output reaches max_tokens, the server does not return an error.
/// Instead, it ends the response normally and gives finish_reason=length. If the caller does not check, it will mistakenly think that the model is completed normally.
/// Must be placed in the outer layer of FunctionInvokingChatClient: when the middle wheel is truncated, there will be no tool calls in this wheel, and the loop will end early.
/// The final response retains the last round of FinishReason, which can be overridden by outer checks.
/// Streaming is not supported yet
/// </summary>
internal class LengthCutoffCheckChatClient(IChatClient innerClient, ILogger logger) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await InnerClient.GetResponseAsync(messages, options, cancellationToken);

        if (response.FinishReason == ChatFinishReason.Length)
        {
            logger.LogError("LLM response truncated (finish_reason=length): context window exhausted or output reaches max_tokens, task cannot continue");
            throw new Exception("LLM response is truncated (finish_reason=length): the context window is exhausted or the output reaches max_tokens, and the model failed to complete this output");
        }

        return response;
    }
}
