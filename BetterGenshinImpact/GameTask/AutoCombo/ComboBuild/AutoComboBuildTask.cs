using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild.FishRelief;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Windows;
using Anthropic;
using CsTrees.Blackboard;
using CsTrees.Composites;
using CsTrees.MEAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI;
using System;
using System.ClientModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Automatic combo tasks
/// Identify the team → Call LLM to build a combo behavior tree node by node through Function Calling → Print the tree to the user
/// Tree construction occurs before the battle begins. The tree is temporarily stored in memory and subsequently integrated into AutoFight for execution.
/// </summary>
[SoloTaskInfo(TaskId, "Automatic combo building", Group = "tool", Order = 440, Scopes = SoloTaskScopes.Standalone)]
public class AutoComboBuildTask : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// Task stability indicator
    /// </summary>
    public const string TaskId = "auto_combo_build";

    /// <summary>The task name used in the log </summary>
    private const string TaskName = "Automatic combo";

    /// <summary>FunctionInvokingChatClient The maximum number of tool call cycles allowed for a single GetResponseAsync</summary>
    private const int MaxToolCallIterations = 128;

    /// <summary>
    /// The default maximum number of output tokens requested by Anthropic.
    /// The default value of Anthropic SDK itself is 1024, which is too small for multiple rounds of tool calls for node-by-node tree building;
    /// And when thinking is turned on, the thinking content is also included in max_tokens. If it is too small, this round will be cut off directly.
    /// </summary>
    private const int AnthropicDefaultMaxOutputTokens = 8192;

    /// <summary>
    /// Identify the operating environment used by the team
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create automatic combo tree building tasks
    /// </summary>
    /// <param name="runtime">Identify the operating environment used by the team</param>
    /// <param name="config">Configure root </param>
    public AutoComboBuildTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Identify the current team and call LLM to build the combo behavior tree. After the construction is completed, it will be temporarily saved to <see cref="AutoComboRuntime.Session"/>.
    /// After getting the creation session, the construction is confirmed and Success is returned; OperationCanceledException is thrown when canceling.
    /// </summary>
    /// <param name="param">No business parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        try
        {
            Logger.LogInformation("{Name}Task started", TaskName);

            var avatars = await EnsureMainUiAndRecognizeTeamAsync(_runtime, _config, Logger, ct);
            var avatarNames = avatars.Select(a => a.Name).ToList();
            Logger.LogInformation("Identify the team:{Avatars}", string.Join("、", avatarNames));

            var config = _config.AutoComboBuildConfig;

            // Only the creation session is temporarily stored; the binding and life cycle of CombatScenes are the responsibility of the consumer (test button/subsequent AutoFight)
            AutoComboRuntime.Session = await BuildComboTreeAsync(avatars, config, Logger, ct);

            // The building session has been generated and temporarily stored, and the building results can be confirmed
            return SoloTaskResult.Success("Combo behavior tree construction completed");
        }
        catch (Exception e)
        {
            Logger.LogError(e, "{Name}Task exception", TaskName);
            throw;
        }
        finally
        {
            Logger.LogInformation("{Name}The mission ends", TaskName);
        }
    }

    /// <summary>
    /// Make sure to identify the party role and return the identified party member after being in the main interface or secret realm
    /// If there is no Paimon icon in the upper left corner of the secret realm, it is not considered the main interface, and pressing ESC opens the secret realm menu. Skip and return to the main interface.
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots and identification, and the identified members are bound to it</param>
    /// <param name="config">Configure root </param>
    /// <param name="logger">Log</param>
    /// <param name="ct">Cancel token</param>
    public static async Task<Avatar[]> EnsureMainUiAndRecognizeTeamAsync(GameRuntime runtime, AllConfig config, ILogger logger, CancellationToken ct)
    {
        // Pressing ESC in the secret realm opens the secret realm menu instead of closing the interface, and you cannot return to the main interface process.
        using (var initialCapture = runtime.CaptureToRectArea())
        {
            if (Bv.IsInDomain(initialCapture))
            {
                logger.LogInformation("Currently in the secret realm, skip and return to the main interface");
            }
            else
            {
                await new ReturnMainUiTask(runtime).Start(ct);
            }
        }

        using var capture = runtime.CaptureToRectArea();
        if (!Bv.IsInMainUi(capture) && !Bv.IsInDomain(capture))
        {
            throw new InvalidOperationException("Unable to return to the main interface or recognize the secret interface, unable to identify team characters");
        }

        var combatScenes = CombatScenes.GetCombatScenesWithRetry(runtime, config);
        var avatars = combatScenes.GetAvatars().ToArray();
        // Enable E-skill ONNX classification recognition
        foreach (var avatar in avatars)
        {
            avatar.EnableESkillClassify = true;
        }

        return avatars;
    }

    /// <summary>
    /// Starting from known team members, call LLM to build a combo behavior tree node by node through Function Calling (excluding role recognition, can be run outside the game)
    /// Team member instances are saved in the build session
    /// The log is injected by the caller: the main task passes TaskControl.Logger, and the single test can pass a custom implementation to avoid touching the static initialization of the main program.
    /// Return to the building session (including builder, blackboard and team members); when exiting abnormally, try to print a preview of the currently built behavior tree to facilitate locating the LLM tree building progress
    /// </summary>
    public static async Task<ComboTreeSession> BuildComboTreeAsync(Avatar[] avatars, AutoComboBuildConfig config, ILogger logger, CancellationToken ct)
    {
        // Display behavior tree floating window: the tree building process (including LLM multiple rounds of preview) is visible in real time
        AutoComboTreeWindowService.Instance.Show();
        AutoComboTreeViewModel.Instance.Clear();
        var avatarNames = avatars.Select(a => a.Name).ToList();
        AutoComboBuildBuilder? builder = null;
        try
        {
            // The team list is injected into the Catalog with the builder, and the node target role is parsed by name during Build; member instances are also injected into the tool host for setting tools to modify their status.
            var blackboard = new Blackboard();
            builder = new AutoComboBuildBuilder(avatars).WithBlackboard(blackboard);
            var tools = new AutoComboBuildTools(builder, avatars);

            var chatClient = CreateChatClient(config, logger, tools, builder);

            var aiFunctions = tools.Tools
                // Disable LLM from calling RunTree/ShowTreeStatus
                .Where(d => !new[] { nameof(AutoComboBuildTools.RunTree), nameof(AutoComboBuildTools.ShowTreeStatus) }.Contains(d.Method.Name))
                .Select(d => AIFunctionFactory.Create(d))
                .ToArray();

            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, BuildSystemMessage(config, avatarNames, logger, isFallback: false)),
                new(ChatRole.User, $"Please build a combat strategy behavior tree for the current team"),
            };
            var options = new ChatOptions { Tools = aiFunctions };

            logger.LogInformation("Start calling LLM to build a behavior tree (model: {Model})", config.ModelName);
            var response = await chatClient.GetResponseAsync(messages, options, ct);
            logger.LogInformation("LLM returns: {Text}", response.Text);

            // When FunctionInvokingChatClient completes normally, each FunctionCallContent has a matching FunctionResultContent (same CallId);
            // When the MaximumIterationsPerRequest upper limit is reached, the last round of calls is not executed. It is the only exit path where there is no paired call, so an error is reported explicitly.
            var executedCallIds = response.Messages.SelectMany(m => m.Contents)
                .OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet();
            if (response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
                .Any(c => !executedCallIds.Contains(c.CallId)))
            {
                throw new Exception($"The LLM tool call cycle has reached the upper limit ({MaxToolCallIterations} round) and the tree has not been completed. There are still unexecuted tool calls in the final response.");
            }

            // LLM has been built through the BuildTree tool; Build again here to get the root node for printing
            var root = builder.Build();

            var ascii = CsTrees.Display.Display.AsciiTree(root);
            // Update the data source of the behavior tree floating window (the tree preview is created once, and the INPC notification is automatically pushed to the UI)
            AutoComboTreeViewModel.Instance.LatestTreeAscii = ascii;
            logger.LogInformation("Generated behavior tree: \n{Tree}", ascii);

            // The second call: attack to achieve success. If it fails, it will be downgraded to using the first character in the team to attack normally.
            AutoComboBuildFallbackBuilder? fallbackBuilder = null;
            try
            {
                fallbackBuilder = await BuildFallbackTreeAsync(avatars, blackboard, config, logger, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Failed to establish a base and was downgraded to a single basic attack leaf.");
                fallbackBuilder = new AutoComboBuildFallbackBuilder(avatars)
                    .WithBlackboard(blackboard)
                        .PushComposite(children => new Sequence("Dirty attack sequence", true, children))
                            .Attack("Downgraded basic attack", avatars[0].Name)
                        .End()
                    .End();
            }

            return new ComboTreeSession
            {
                Builder = builder,
                Blackboard = blackboard,
                FallbackBuilder = fallbackBuilder!,
                Avatars = avatars,
                BuiltAt = DateTimeOffset.Now,
            };
        }
        catch (Exception e)
        {
            logger.LogError(e, "Exception in construction");
            if (builder is not null)
            {
                try
                {
                    // Preview does not consume the builder, the scope is not closed and is presented as a placeholder node and automatically rolled back
                    var preview = builder.Preview();
                    var previewAscii = CsTrees.Display.Display.AsciiTree(preview);
                    AutoComboTreeViewModel.Instance.LatestTreeAscii = previewAscii;
                    logger.LogInformation("Behavior tree preview when exception occurs: \n{Tree}", previewAscii);
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Behavior tree preview failed: {Message}", ex.Message);
                }
            }

            throw;
        }
        finally
        {
            AutoComboTreeWindowService.Instance.Hide();
        }
    }

    /// <summary>
    /// Call LLM to build a comprehensive attack behavior tree (the root sequence has been pre-built, and the tool call only contains basic action leaves)
    /// The caller needs to be fault-tolerant: when this method is abnormal, the bottom tree is missing and is downgraded to a single basic attack leaf at runtime.
    /// </summary>
    private static async Task<AutoComboBuildFallbackBuilder> BuildFallbackTreeAsync(
        Avatar[] avatars, Blackboard blackboard, AutoComboBuildConfig config, ILogger logger, CancellationToken ct)
    {
        var avatarNames = avatars.Select(a => a.Name).ToList();

        var builder = new AutoComboBuildFallbackBuilder(avatars).WithBlackboard(blackboard).PushComposite(children => new Sequence("Dirty attack sequence", true, children));
        var tools = new AutoComboBuildFallbackTools(builder);

        var chatClient = CreateChatClient(config, logger, tools, null, builder);

        var aiFunctions = tools.Tools
            // Disable LLM from calling RunTree/ShowTreeStatus
            .Where(d => !new[] { nameof(AutoComboBuildTools.RunTree), nameof(AutoComboBuildTools.ShowTreeStatus) }.Contains(d.Method.Name))
            .Select(d => AIFunctionFactory.Create(d))
            .ToArray();

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemMessage(config, avatarNames, logger, isFallback: true)),
            new(ChatRole.User, $"Please build a thorough attack behavior tree for the current team"),
        };
        var options = new ChatOptions { Tools = aiFunctions };

        logger.LogInformation("Start calling LLM to build a bottom-up behavior tree (model: {Model})", config.ModelName);
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        logger.LogInformation("LLM returns: {Text}", response.Text);

        // The same pairing check as the main tree: the last round of calls is not executed when the iteration limit is reached, so as to explicitly report an error
        var executedCallIds = response.Messages.SelectMany(m => m.Contents)
            .OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet();
        if (response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
            .Any(c => !executedCallIds.Contains(c.CallId)))
        {
            throw new Exception($"The tool invocation cycle of Doudoujiu has reached the upper limit ({MaxToolCallIterations} round) and has not yet been completed. There are still unexecuted tool calls in the final response.");
        }

        var root = builder.Build();
        var ascii = CsTrees.Display.Display.AsciiTree(root);
        // The pocket tree is written into the pocket field of the floating window (INPC notification is automatically pushed to the UI)
        AutoComboTreeViewModel.Instance.LatestFallbackTreeAscii = ascii;
        logger.LogInformation("The generated behavioral tree: \n{Tree}", ascii);

        return builder;
    }

    /// <summary>
    /// System message: Rendering envelopes are sent when entering the Fayu website (prompt words and tools are rebuilt by the gateway according to the list), and other service providers send built-in/custom prompt words
    /// </summary>
    private static string BuildSystemMessage(AutoComboBuildConfig config, List<string> avatarNames, ILogger logger, bool isFallback)
    {
        if (AutoComboLlmProvider.Normalize(config.Provider) == AutoComboLlmProvider.FishRelief)
        {
            return FishReliefEnvelope.Build(
                isFallback ? FishReliefEnvelope.TaskFallback : FishReliefEnvelope.TaskMain,
                avatarNames);
        }

        return isFallback
            ? AutoComboBuildPrompts.BuildFallback(avatarNames, config, logger)
            : AutoComboBuildPrompts.BuildMain(avatarNames, config, logger);
    }

    /// <summary>
    /// Create IChatClient with tool call loop based on LLM configuration
    /// </summary>
    private static IChatClient CreateChatClient(AutoComboBuildConfig config, ILogger logger, IBuildToolsState buildTools, AutoComboBuildBuilder? mainBuilder, AutoComboBuildFallbackBuilder? fallbackBuilder = null)
    {
        var provider = AutoComboLlmProvider.Normalize(config.Provider);
        var modelName = ResolveModelName(config.ModelName);

        // OpenAI compatible endpoint must be provided by the user (Fayu Station uses the built-in gateway address); Anthropic is allowed to be left blank, and the SDK uses the official address
        var endpoint = AutoComboLlmEndpoint.Resolve(config.PlanningLlmEndpoint, provider, out var isLoopback);

        // The key is sent with each request, and will be exposed in plain text on the network during non-HTTPS transmission; the fish station is uniformly authenticated by the gateway, and the local loopback address (local transit/local model) is also exempted
        if (string.IsNullOrWhiteSpace(config.ApiKey) && AutoComboLlmEndpoint.RequiresApiKey(provider, isLoopback))
        {
            throw new Exception("Please configure the LLM key in the 'Auto Combo' card on the task settings page first (except for the local loopback address and fish station)");
        }

        IChatClient client = provider == AutoComboLlmProvider.Anthropic
            ? CreateAnthropicChatClient(config, endpoint, modelName)
            : CreateOpenAiCompatibleChatClient(config, endpoint!, modelName);

        // CsTrees.MEAI comes with tree field clipping decoration: remove the old tree preview in the history before each request (only keep the last one), reducing multi-round token consumption
        client = new CompactResultChatClient(client);

        // Conversation record decoration: record the content sent to LLM and the content sent by LLM round by round (the original response before reverting to parsing, the original XML text hidden in reasoning/text), making it easy to observe the intermediate multi-round process of FunctionInvokingChatClient
        client = new ConversationLoggingChatClient(client, logger);

        // XML tool call fallback parsing decoration: the parsing model stuffs the XML tool_calls in reasoning/text and injects a separate tool_calls field;
        // Placed outside the record layer, the rollback analysis alarm will be printed before the "LLM issued" log.
        client = new XmlToolCallFallbackParseChatClient(client, logger);

        // CsTrees.MEAI comes with tools to block decoration: the builder blocks ResetTree/Undo when it is still in the initial checkpoint (empty tree) to avoid misuse of the model without any context.
        client = new ResetTreeGuardChatClient(client, buildTools);

        // Midway behavior tree preview refresh decoration: each round of request entry writes the current builder preview to AutoComboRuntime for UI floating window display
        client = new TreePreviewRefreshChatClient(client, logger, buildTools, mainBuilder, fallbackBuilder);

        // Outer decoration: automatically execute LLM tool calls and return the results, looping until LLM outputs the final reply
        client = new FunctionInvokingChatClient(client)
        {
            MaximumIterationsPerRequest = MaxToolCallIterations,
            IncludeDetailedErrors = true
        };

        // Truncation check decoration: LLM explicitly reports an error when it is truncated due to context exhaustion or reaching max_tokens (finish_reason=length)
        return new LengthCutoffCheckChatClient(client, logger);
    }

    /// <summary>
    /// Take the actual requested model name: it must be explicitly selected by the user, without any built-in secrecy
    /// </summary>
    private static string ResolveModelName(string modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            throw new Exception("No LLM model selected: Please fill in or select in the 'Auto Combo' card on the task settings page");
        }

        return modelName;
    }

    /// <summary>
    /// Create an IChatClient with an OpenAI compatible endpoint.
    /// </summary>
    private static IChatClient CreateOpenAiCompatibleChatClient(AutoComboBuildConfig config, Uri endpoint, string modelName)
    {
        // Inject native JSON request/response logs in front of the HTTP transport layer to verify the original content ultimately sent to the API and returned by the API
        var openAiOptions = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            NetworkTimeout = TimeSpan.FromMinutes(10),
        };

        // Passing a placeholder when the key is empty: the OpenAI client rejects the empty key and the local service does not verify the value of the header
        var apiKey = string.IsNullOrWhiteSpace(config.ApiKey) ? "missing-api-key" : config.ApiKey;
        var openAiClient = new OpenAIClient(new ApiKeyCredential(apiKey), openAiOptions);
        return openAiClient.GetChatClient(modelName).AsIChatClient();
    }

    /// <summary>
    /// Create an IChatClient for Anthropic's official Messages API.
    /// The returned client will map stop_reason to ChatFinishReason (max_tokens → Length),
    /// Therefore, the outer truncation check decoration is also effective for both service providers.
    /// </summary>
    private static IChatClient CreateAnthropicChatClient(AutoComboBuildConfig config, Uri? endpoint, string modelName)
    {
        var anthropicClient = new AnthropicClient
        {
            ApiKey = config.ApiKey,

            // When the address is left blank, it will fall back to the official address; when filling in, remove the trailing slash to avoid forming a double slash with the /v1/messages spliced ​​by the SDK itself.
            // (The service root address should be filled in here, excluding /v1)
            BaseUrl = AutoComboLlmEndpoint.ResolveAnthropicBaseUrl(endpoint),
        };

        return anthropicClient.AsIChatClient(modelName, AnthropicDefaultMaxOutputTokens);
    }
}
