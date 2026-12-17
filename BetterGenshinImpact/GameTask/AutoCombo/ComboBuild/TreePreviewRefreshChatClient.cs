using BetterGenshinImpact.ViewModel.Windows;
using CsTrees.Display;
using CsTrees.MEAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Decorator: The behavior tree preview is refreshed midway. The current builder preview ASCII is calculated at the entry of each round of LLM request.
/// Updated AutoComboTreeViewModel.Instance.LatestTreeAscii for floating window binding display, allowing users to see the LLM multi-round tree building process in real time.
/// It must be placed inside the FunctionInvokingChatClient, so that every request in the tool call loop will pass through here;
/// At this time, the builder reflects the status after the last round of tool execution (the tool is executed by the outer layer after the previous round of response returns).
/// The tree will not be rendered when no nodes have been added (it is still at the initial checkpoint, for example, only non-tree-building tools such as SetManualSkillCd have been adjusted in the first round).
/// </summary>
/// <param name="buildTools">Tool host status, used to determine whether the builder is still at the initial checkpoint (empty tree) </param>
/// <param name="mainBuilder">Main tree builder (closure reference capture); the main tree has been finalized during the tree building phase, pass null to skip the main tree refresh</param>
/// <param name="fallbackBuilder">Douboti tree builder (the root Sequence has been pre-built); in the main tree building phase, the Douboti builder is null when it has not been created yet, and </param> is passed in during the Douboti tree building phase.
internal class TreePreviewRefreshChatClient(
    IChatClient innerClient,
    ILogger logger,
    IBuildToolsState buildTools,
    AutoComboBuildBuilder? mainBuilder,
    AutoComboBuildFallbackBuilder? fallbackBuilder = null) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        RefreshPreview();
        return await InnerClient.GetResponseAsync(messages, options, cancellationToken);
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
    /// Calculate the current builder preview and update AutoComboTreeViewModel.Instance.LatestTreeAscii
    /// LLM calls are not affected when an exception is thrown: failure to refresh the preview only loses the UI display and should not interrupt the creation
    /// </summary>
    private void RefreshPreview()
    {
        try
        {
            var vm = AutoComboTreeViewModel.Instance;

            // Main tree: No rendering when the tree is empty (initial checkpoint) to avoid meaningless refresh; the main tree has been finalized (mainBuilder is null) during the tree building stage and will not be overwritten.
            if (mainBuilder is not null && !buildTools.IsAtInitialCheckpoint)
            {
                vm.LatestTreeAscii = Display.AsciiTree(mainBuilder.Preview());
            }

            // Bottom tree: The root sequence has been pre-built and is rendered directly; if the main tree construction stage is not passed in, it will be skipped.
            if (fallbackBuilder is not null)
            {
                vm.LatestFallbackTreeAscii = Display.AsciiTree(fallbackBuilder.Preview());
            }
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Behavior tree preview refresh failed");
        }
    }
}
