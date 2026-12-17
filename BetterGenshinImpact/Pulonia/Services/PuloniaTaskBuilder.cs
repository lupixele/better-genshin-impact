using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Centrally expand references, parse parameters, and run-ready prototypes of fixed resource versions without touching the game environment.
/// </summary>
public sealed class PuloniaTaskBuilder
{
    /// <summary>
    /// Read the same storage entry that references the plan and setup scheme.
    /// </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>Shared warehouse storage of fixed resource versions. </summary>
    private readonly ScriptRepositoryStore _repositories;

    /// <summary>
    /// Use storage to create preparation portals.
    /// </summary>
    public PuloniaTaskBuilder(PuloniaTaskStore store, ScriptRepositoryStore? repositories = null)
    {
        _store = store;
        _repositories = repositories ?? ScriptRepositoryStore.Shared;
    }

    /// <summary>
    /// The editing model and preparation options are fixed first, and then the read-only tree is generated in the background.
    /// </summary>
    public Task<PuloniaTaskSnapshot> BuildAsync(PuloniaTaskPlan plan, PuloniaTaskBuildOptions options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(options);
        if (options.Definitions is null || options.PathVariables is null || options.ParameterOverrides is null
            || string.IsNullOrWhiteSpace(options.BaseDirectory))
            throw new PuloniaTaskValidationException(plan.Id, "The collection of preparation options or the resource base directory cannot be empty.");
        var fixedPlan = PuloniaTaskJson.ClonePlan(plan);
        var fixedOptions = PuloniaTaskJson.Read<PuloniaTaskBuildOptions>(PuloniaTaskJson.Write(options));
        if (fixedOptions.TargetTaskId is { } targetId)
        {
            // Disable out-of-scope siblings, retaining ancestor policies, stable addresses, and full configuration snapshots.
            if (!RestrictToTarget(fixedPlan.RootTask, targetId))
                throw new PuloniaTaskValidationException(targetId, "The target node of the trigger does not exist.");
        }
        if (fixedOptions.MaxDepth is <= 0 or > PuloniaTaskValidator.MaxTreeDepth
            || fixedOptions.MaxNodes is <= 0 or > PuloniaTaskValidator.MaxTreeNodes)
            throw new PuloniaTaskValidationException(plan.Id, "Preparation depth or quantity limit exceeds supported range.");

        // Both scanning and hashing occur in the background; the input copy is fixed before being returned to the Task and is unaffected by subsequent edits.
        return Task.Run(async () =>
        {
            using var context = new BuildContext(fixedOptions, ct);
            // The capability description comes from the executor code, and the validity is guaranteed by PuloniaTaskValidator.ValidateDefinitions in unit testing (or registration),
            // Do not recheck all instructions at each preparation.
            // When the plan specifies an account, first fix the account information: the account must exist and fill in the UID, because switching and verification both find the target by UID.
            var account = await ResolveSpecifiedAccountAsync(fixedPlan, ct).ConfigureAwait(false);
            var planGraph = await PuloniaTaskValidator.ValidatePlanReferencesAsync(fixedPlan,
                _store.LoadPlanAsync, ct).ConfigureAwait(false);
            foreach (var referencedPlan in planGraph.Values)
                RegisterPlan(context, referencedPlan);
            var root = await BuildTaskAsync(context, fixedPlan, fixedPlan.RootTask, fixedPlan.Id,
                true, new PuloniaTaskPolicy(), [], new HashSet<string> { fixedPlan.Id }, 0).ConfigureAwait(false);
            foreach (var address in fixedOptions.ParameterOverrides.Keys)
            {
                if (!context.UsedCallOverrides.Contains(address))
                    throw new PuloniaTaskValidationException(address, "The call override does not point to a specific task that is enabled.");
            }
            ct.ThrowIfCancellationRequested();
            return new PuloniaTaskSnapshot(fixedPlan, account, root, context.PlanJson, context.ProfileJson);
        }, ct);
    }

    /// <summary>
    /// Read the account information specified by the plan and make a copy. Modifying the account directory or plan during queuing will not affect this run; when following the current account, null is returned.
    /// Account pictures are created every time they are collected or imported and are not overwritten. Snapshots record the picture path to fix the content.
    /// </summary>
    /// <param name="plan">Pinned plan copy</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>A copy of account information; null when following the current account</returns>
    /// <exception cref="PuloniaTaskValidationException">The specified account does not exist or does not have UID</exception>
    private async Task<PuloniaGenshinAccountProfile?> ResolveSpecifiedAccountAsync(PuloniaTaskPlan plan, CancellationToken ct)
    {
        if (plan.AccountId is not { } accountId)
            return null;
        var accounts = await _store.LoadAccountSettingsAsync(ct).ConfigureAwait(false);
        var account = accounts.Accounts.SingleOrDefault(item => item.Id == accountId)
                      ?? throw new PuloniaTaskValidationException(plan.Id + "/account_id", "The account specified in the plan does not exist, please select a new running account.");
        if (string.IsNullOrEmpty(account.Uid))
            throw new PuloniaTaskValidationException(plan.Id + "/account_id",
                $"The account '{account.Name}' specified in the plan has no UID filled in, and cannot be switched and verified by UID; please fill in the UID first or follow the current account instead.");
        return PuloniaTaskJson.Read<PuloniaGenshinAccountProfile>(PuloniaTaskJson.Write(account));
    }

    /// <summary>Only the target subtree and its ancestors are allowed to participate in preparation; out-of-scope nodes are retained but will not read resources. </summary>
    private static bool RestrictToTarget(PuloniaTask task, string targetId)
    {
        if (task.Id == targetId)
            return true;
        var found = false;
        foreach (var child in task.Children)
        {
            var contains = RestrictToTarget(child, targetId);
            if (!contains) child.IsEnabled = false;
            found |= contains;
        }
        return found;
    }

    /// <summary>
    /// Nodes are built recursively; each step is limited by cancellation, depth, and total number of nodes.
    /// </summary>
    /// <param name="chain">The ancestor’s setting chain, from outside to inside, does not include this node. </param>
    /// <param name="referenceLevel">
    /// Only passed in when building the root of the referenced plan: the setting layer of the referenced node, ranked after the referenced plan root and before the internal node,
    /// Causes the settings on the referencing node to override the plan-level settings for the referenced plan, while the settings on the internal node are always preserved.
    /// </param>
    private async Task<PuloniaTaskPreparedTask> BuildTaskAsync(BuildContext context, PuloniaTaskPlan plan,
        PuloniaTask task, string parentAddress, bool parentEnabled, PuloniaTaskPolicy inheritedPolicy,
        IReadOnlyList<PuloniaSettingLevel> chain, HashSet<string> planStack, int depth, string? sourceTaskId = null,
        PuloniaSettingLevel? referenceLevel = null)
    {
        context.Cancellation.ThrowIfCancellationRequested();
        var address = parentAddress + "/" + task.Id;
        if (depth > context.Options.MaxDepth || ++context.NodeCount > context.Options.MaxNodes)
            throw new PuloniaTaskValidationException(address, "引用、目录或分组重复展开超过深度/数量限制。");
        var enabled = parentEnabled && task.IsEnabled;
        var policy = MergePolicy(inheritedPolicy, task.Policy);
        var children = new List<PuloniaTaskPreparedTask>();
        var parameters = new JObject();
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingSources = new Dictionary<string, string>(StringComparer.Ordinal);
        string? path = task.Path;
        string? version = null;

        if (!enabled)
        {
            // Disabled structures and active switches are retained, resources/schemes are not read, and verified reference plans are not expanded.
            parameters = (JObject)task.Parameters.DeepClone();
            foreach (var child in task.Children)
                children.Add(await BuildTaskAsync(context, plan, child, address, false, policy,
                    chain, planStack, depth + 1).ConfigureAwait(false));
        }
        else if (task.TaskType == "group" && task.Source is { Kind: "plan" } planSource)
        {
            var targetId = planSource.PlanId!;
            if (planStack.Contains(targetId))
                throw new PuloniaTaskValidationException(address, $"Plan reference forms cycle: {targetId}.");
            var target = context.Plans[targetId];
            var nextStack = new HashSet<string>(planStack, StringComparer.Ordinal) { targetId };

            // Shared settings continue to propagate across references: external ancestor → referenced plan root → referencing node → referenced plan internal node.
            var referenceSettings = await CreateLevelAsync(context, task, address).ConfigureAwait(false);
            var repeatCount = task.RepeatCount ?? 1;
            for (var iteration = 1; iteration <= repeatCount; iteration++)
            {
                var iterationAddress = GetGroupIterationAddress(address, repeatCount, iteration);
                children.Add(await BuildTaskAsync(context, target, target.RootTask,
                    iterationAddress + "/@" + targetId, true,
                    MergePolicy(new PuloniaTaskPolicy(), task.Policy), chain,
                    nextStack, depth + 1, referenceLevel: referenceSettings).ConfigureAwait(false));
            }
        }
        else if (task.TaskType == "group")
        {
            var repeatCount = task.RepeatCount ?? 1;
            // This group of settings is appended as the innermost layer; the root of the referenced plan is followed by the settings layer of the referencing node.
            var ownLevel = await CreateLevelAsync(context, task, address).ConfigureAwait(false);
            IReadOnlyList<PuloniaSettingLevel> nestedChain = referenceLevel is null
                ? [.. chain, ownLevel]
                : [.. chain, ownLevel, referenceLevel];
            if (task.Source is { Kind: "directory" } directory)
            {
                // Resources in the directory are uniformly expressed as relative paths: warehouse resources are listed from fixed snapshots, and local resources scan the disk.
                IReadOnlyList<(string Relative, string? File)> entries;
                if (directory.Resource is { } directoryResource)
                {
                    var snapshot = await OpenRetainedSnapshotAsync(context, directoryResource, directory.TaskType!)
                        .ConfigureAwait(false);
                    entries = ScriptRepositoryStore.ListDirectoryResources(snapshot, directoryResource.RelativePath,
                            directory.Recursive).Select(relative => (relative, (string?)null)).ToArray();
                    if (entries.Count > context.Options.MaxNodes)
                        throw new PuloniaTaskValidationException(address, "The resource directory exceeds the limit of the number of scans.");
                }
                else
                {
                    path = ResolvePath(context, directory.Path!, address);
                    var directoryPath = path;
                    entries = EnumerateFiles(context, directoryPath, "*.json", directory.Recursive, address)
                        .Select(file => (NormalizeRelativePath(directoryPath, file), (string?)file)).ToArray();
                }
                // The ID comes from the relative resource location and has nothing to do with the file content, array order, and group name; two files that differ only in upper and lower case will get the same ID, and an error will be clearly reported.
                var generatedIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    if (!generatedIds.Add(PuloniaId.FromResourcePath(entry.Relative)))
                        throw new PuloniaTaskValidationException(address, $"Resource {entry.Relative} in the directory was generated with the same node ID as other resources.");
                }
                var manifest = new List<(string RelativePath, string? Version)>();
                for (var iteration = 1; iteration <= repeatCount; iteration++)
                {
                    var iterationAddress = GetGroupIterationAddress(address, repeatCount, iteration);
                    foreach (var (relative, file) in entries)
                    {
                        var generatedTask = new PuloniaTask
                        {
                            Id = PuloniaId.FromResourcePath(relative),
                            Name = System.IO.Path.GetFileNameWithoutExtension(relative),
                            TaskType = directory.TaskType!,
                            Path = file,
                            Resource = directory.Resource?.WithPath(directory.Resource.RelativePath + "/" + relative)
                        };
                        var prepared = await BuildTaskAsync(context, plan, generatedTask, iterationAddress, true, policy,
                            nestedChain, planStack, depth + 1, task.Id).ConfigureAwait(false);
                        children.Add(prepared);
                        if (iteration == 1)
                            manifest.Add((relative, prepared.ResourceVersion));
                    }
                }
                // Use the same manifest format as creation tasks and update checks: relative path\0subresource fingerprint\n.
                version = PuloniaTaskResourceFingerprint.ComputeManifestVersion(manifest);
                if (directory.Version is not null && directory.Version != version)
                    throw new PuloniaTaskValidationException(address, "The content of the reference directory is inconsistent with the fixed version. Please confirm the new content and update the plan.");
            }
            else
            {
                for (var iteration = 1; iteration <= repeatCount; iteration++)
                {
                    var iterationAddress = GetGroupIterationAddress(address, repeatCount, iteration);
                    foreach (var child in task.Children)
                        children.Add(await BuildTaskAsync(context, plan, child, iterationAddress, true, policy,
                            nestedChain, planStack, depth + 1).ConfigureAwait(false));
                }
            }
        }
        else
        {
            var definition = PuloniaParameterResolver.FindDefinition(context.Options.Definitions, task)
                             ?? throw new PuloniaTaskValidationException(address, $"Unregistered capabilities or resources{task.TaskType}/{task.Path}。");

            // 1. Add the setting chain to the task itself; the plan is only read once during this preparation. If it is missing, an error will be reported when establishing the level.
            var ownLevel = await CreateLevelAsync(context, task, address).ConfigureAwait(false);
            IReadOnlyList<PuloniaSettingLevel> leafChain = [.. chain, ownLevel];

            // 2. Share the same set of hierarchical parsing with the interface preview, and then report shared setting conflicts and call coverage issues as errors according to the requirements for run preparation.
            var hasCallOverride = context.Options.ParameterOverrides.TryGetValue(address, out var callValues);
            if (hasCallOverride && callValues is null)
                throw new PuloniaTaskValidationException(address, "The calling override must be an object.");
            var resolution = PuloniaParameterResolver.Resolve(task, definition, leafChain, callValues);
            if (resolution.ConflictingParameters.Count > 0)
                throw new PuloniaTaskValidationException(address,
                    $"Task parameters {string.Join('、', resolution.ConflictingParameters)} belong to shared settings, please modify them in shared settings.");
            if (resolution.ConflictingCallParameters.Count > 0)
                throw new PuloniaTaskValidationException(address,
                    $"Calling an override cannot directly modify the parameters of the shared settings override {string.Join('、', resolution.ConflictingCallParameters)}.");
            if (resolution.UnusedLeafSettings.Count > 0)
                throw new PuloniaTaskValidationException(address,
                    $"Task type {task.TaskType} does not use shared settings {string.Join('、', resolution.UnusedLeafSettings)}.");
            if (hasCallOverride)
                context.UsedCallOverrides.Add(address);

            // 3. The source text is persisted with the running snapshot
            parameters = resolution.Parameters;
            foreach (var (name, layer) in resolution.Sources)
                sources[name] = DescribeSource(layer, task, address);
            foreach (var key in resolution.BoundSettingKeys)
                settingSources[key] = DescribeSettingSource(resolution.Settings.Sources[key]);
            PuloniaTaskValidator.ValidateParameters(parameters, definition.ParameterSchema, address + "/parameters");
            if (task.TaskType is "javascript" or "pathing" or "keymouse")
            {
                if (task.Resource is { } resource)
                {
                    // Warehouse resources do not write native paths: the executor only reads from the retained archive by resource, and the fingerprint is calculated on the fixed snapshot.
                    var snapshot = await OpenRetainedSnapshotAsync(context, resource, task.TaskType).ConfigureAwait(false);
                    path = null;
                    version = ComputeRepositoryVersion(context, snapshot, resource, task.TaskType, address);
                }
                else
                {
                    path = ResolvePath(context, task.Path!, address, definition.ResourceBaseDirectory);
                    try
                    {
                        version = task.TaskType == "javascript"
                            ? await HashDirectoryAsync(context, path, address).ConfigureAwait(false)
                            : await HashFileAsync(context, path, address).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new PuloniaTaskValidationException(address, $"Unable to read capability resource {path}: {ex.Message}", ex);
                    }
                }
                if (task.ResourceVersion is not null && task.ResourceVersion != version)
                    throw new PuloniaTaskValidationException(address,
                        "The resource content is inconsistent with the version fixed when the task was created. Please confirm the update in the task plan before running it.");
            }
        }

        return new PuloniaTaskPreparedTask(plan.Id, task.Id, sourceTaskId ?? task.Id, address, task.Name,
            task.TaskType, enabled, path, version, parameters, sources, policy, children, task.Resource ?? task.Source?.Resource,
            task.TaskType == "pathing" && enabled
                ? PuloniaRouteCooldown.Resolve(path, task.Resource, parameters) : null, settingSources);
    }

    /// <summary>
    /// The round address is only added when the group is executed for multiple rounds, and the original task address of the ordinary group remains unchanged.
    /// </summary>
    private static string GetGroupIterationAddress(string address, int repeatCount, int iteration)
        => repeatCount > 1 ? address + "/#" + iteration : address;

    /// <summary>
    /// Establish the setting layer of the node and fix its scheme; the same scheme is only read once in this preparation. If it is missing, an error will be reported directly and the request will not be added to the queue.
    /// </summary>
    private async Task<PuloniaSettingLevel> CreateLevelAsync(BuildContext context, PuloniaTask task, string address)
    {
        if (task.ProfileId is not { } profileId)
            return new PuloniaSettingLevel(task, address, null);
        if (!context.Profiles.TryGetValue(profileId, out var profile))
        {
            profile = await _store.LoadProfileAsync(profileId, context.Cancellation).ConfigureAwait(false)
                      ?? throw new PuloniaTaskValidationException(address, $"Setting scheme {profileId} does not exist.");
            context.Profiles.Add(profileId, profile);
            context.ProfileJson.Add(profileId, PuloniaTaskJson.WriteProfile(profile));
        }
        return new PuloniaSettingLevel(task, address, profile);
    }

    /// <summary>
    /// Generate the top-level parameter source text written to the running snapshot: the default value has a type, the shared settings are recorded as settings, and the node parameters and call overrides point to the running address.
    /// </summary>
    private static string DescribeSource(PuloniaParameterLayer layer, PuloniaTask task, string address) => layer switch
    {
        PuloniaParameterLayer.Default => "default/" + task.TaskType,
        PuloniaParameterLayer.Settings => "settings",
        PuloniaParameterLayer.Node => address,
        PuloniaParameterLayer.Call => "call/" + address,
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, "Unknown parameter source level.")
    };

    /// <summary>
    /// Generate shared settings source text for writing running snapshots: default, node/&lt;address&gt; or profile/&lt;Scheme ID&gt;@&lt;address&gt;.
    /// </summary>
    private static string DescribeSettingSource(PuloniaSettingSource source) => source.Kind switch
    {
        PuloniaSettingSourceKind.Default => "default",
        PuloniaSettingSourceKind.Node => "node/" + source.Level!.Location,
        PuloniaSettingSourceKind.Profile => "profile/" + source.Level!.Node.ProfileId + "@" + source.Level.Location,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "Unknown sharing settings source.")
    };

    /// <summary>
    /// For each inheritable field of the merge policy, 0 is not treated as unfilled.
    /// </summary>
    private static PuloniaTaskPolicy MergePolicy(PuloniaTaskPolicy inherited, PuloniaTaskPolicy current) => new()
    {
        TimeoutSeconds = current.TimeoutSeconds ?? inherited.TimeoutSeconds,
        FailureBehavior = current.FailureBehavior ?? inherited.FailureBehavior ?? "stop_plan",
        MaxRetries = current.MaxRetries ?? inherited.MaxRetries ?? 0,
        RetryDelaySeconds = current.RetryDelaySeconds ?? inherited.RetryDelaySeconds ?? 0
    };

    /// <summary>
    /// Each plan and its parameter sources are cached, and repeated references always use the same revision.
    /// The plan has been verified by <see cref="PuloniaTaskValidator.ValidatePlanReferencesAsync"/> and will be output directly here without repeated verification.
    /// </summary>
    private static void RegisterPlan(BuildContext context, PuloniaTaskPlan plan)
    {
        context.Plans.Add(plan.Id, plan);
        context.PlanJson.Add(plan.Id, PuloniaTaskJson.Write(plan));
    }

    /// <summary>
    /// Parse explicit path variables; unknown variables report an error at the original node.
    /// </summary>
    private static string ResolvePath(BuildContext context, string path, string address, string? baseDirectory = null)
    {
        var expanded = Regex.Replace(path, "\\{([^{}]+)\\}", match =>
            context.Options.PathVariables.TryGetValue(match.Groups[1].Value, out var value)
                ? value
                : throw new PuloniaTaskValidationException(address, $"Unknown path variable {match.Value}."));
        if (expanded.Contains('{') || expanded.Contains('}'))
            throw new PuloniaTaskValidationException(address, "Resource path contains unresolved variables.");
        return System.IO.Path.GetFullPath(expanded,
            System.IO.Path.GetFullPath(baseDirectory ?? context.Options.BaseDirectory));
    }

    /// <summary>
    /// Limited scanning of directories, skipping reparse points and stable sorting; access failures cannot generate empty placeholders.
    /// </summary>
    private static string[] EnumerateFiles(BuildContext context, string path, string pattern, bool recursive, string address)
    {
        var key = (path, pattern, recursive);
        if (context.DirectoryFiles.TryGetValue(key, out var cached))
            return cached;
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new PuloniaTaskValidationException(address, "Directory references cannot point directly to reparse points.");
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            var pending = new Stack<(string Directory, int Depth)>();
            pending.Push((path, 0));
            var directoryCount = 1;
            var files = new List<string>();
            while (pending.TryPop(out var current))
            {
                context.Cancellation.ThrowIfCancellationRequested();
                foreach (var file in Directory.EnumerateFiles(current.Directory, pattern, options))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    if (files.Count >= context.Options.MaxNodes)
                        throw new PuloniaTaskValidationException(address, "The resource directory exceeds the limit of the number of scans.");
                    files.Add(file);
                }
                if (!recursive)
                    continue;
                foreach (var directory in Directory.EnumerateDirectories(current.Directory, "*", options))
                {
                    context.Cancellation.ThrowIfCancellationRequested();
                    if (current.Depth >= context.Options.MaxDepth || ++directoryCount > context.Options.MaxNodes)
                        throw new PuloniaTaskValidationException(address, "The directory level or number exceeds the limit, and only part of the content cannot be expanded.");
                    pending.Push((directory, current.Depth + 1));
                }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            var result = files.ToArray();
            context.DirectoryFiles.Add(key, result);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PuloniaTaskValidationException(address, $"Unable to read reference directory {path}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Only the fingerprints of manifest.json and main.js in the JS root directory are fixed; the script engine is not loaded and other resources are not scanned.
    /// </summary>
    private static async Task<string> HashDirectoryAsync(BuildContext context, string path, string address)
    {
        // The same manifest as ComputeJavaScriptVersionAsync, except that the single file hash has been deduplicated and cached this time.
        var manifest = new List<(string RelativePath, string? Version)>();
        foreach (var file in PuloniaTaskResourceFingerprint.GetJavaScriptResourceFiles(path, context.Cancellation))
            manifest.Add((NormalizeRelativePath(path, file), await HashFileAsync(context, file, address).ConfigureAwait(false)));
        return PuloniaTaskResourceFingerprint.ComputeManifestVersion(manifest);
    }

    /// <summary>
    /// Record the file content hash; the same file is only read once in this preparation.
    /// </summary>
    private static async Task<string> HashFileAsync(BuildContext context, string path, string address)
    {
        context.Cancellation.ThrowIfCancellationRequested();
        if (context.ResourceHashes.TryGetValue(path, out var cached))
            return cached;
        if (context.ResourceHashes.Count >= context.Options.MaxNodes)
            throw new PuloniaTaskValidationException(address, "The total number of resource files this time exceeds the limit.");
        var hash = await PuloniaTaskResourceFingerprint.ComputeFileVersionAsync(path, context.Cancellation)
            .ConfigureAwait(false);
        context.ResourceHashes.Add(path, hash);
        return hash;
    }

    /// <summary>
    /// Unify relative path separators for identity and inventory fingerprinting.
    /// </summary>
    private static string NormalizeRelativePath(string directory, string file)
        => PuloniaTaskResourceFingerprint.NormalizeRelativePath(directory, file);

    /// <summary>
    /// Confirm that the warehouse resources have been reserved and return the fixed snapshot of the revision in this preparation; the snapshot of the same revision is reused within one preparation.
    /// The cached snapshot will be reopened when it does not contain the newly reserved range, and will be released uniformly after the preparation is completed.
    /// </summary>
    private async Task<ScriptRepositorySnapshot> OpenRetainedSnapshotAsync(BuildContext context,
        ScriptResourceReference reference, string taskType)
    {
        await _repositories.RetainAsync(reference, taskType, context.Cancellation).ConfigureAwait(false);
        var key = (reference.RepositoryId, reference.ApprovedRevision);
        var source = "repo/" + reference.RelativePath;
        if (context.Snapshots.TryGetValue(key, out var cached)
            && (cached.FileExists(source) || cached.DirectoryExists(source)))
            return cached;
        cached?.Dispose();
        var snapshot = await _repositories.OpenApprovedAsync(reference, context.Cancellation).ConfigureAwait(false);
        context.Snapshots[key] = snapshot;
        return snapshot;
    }

    /// <summary>
    /// The warehouse resource fingerprint is calculated on the fixed snapshot, and the algorithm is consistent with the creation task and update check; the same resource is only calculated once in this preparation.
    /// </summary>
    private static string ComputeRepositoryVersion(BuildContext context, ScriptRepositorySnapshot snapshot,
        ScriptResourceReference reference, string taskType, string address)
    {
        context.Cancellation.ThrowIfCancellationRequested();
        var key = (reference.RepositoryId, reference.ApprovedRevision, reference.RelativePath, taskType);
        if (context.RepositoryVersions.TryGetValue(key, out var cached))
            return cached;
        if (context.RepositoryVersions.Count + context.ResourceHashes.Count >= context.Options.MaxNodes)
            throw new PuloniaTaskValidationException(address, "The total number of resource files this time exceeds the limit.");
        try
        {
            var version = PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot, reference.RelativePath, taskType);
            context.RepositoryVersions.Add(key, version);
            return version;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            throw new PuloniaTaskValidationException(address, $"Unable to read warehouse resource {reference.RelativePath}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The cache and budget are only prepared once and do not share variable state across runs; the fixed snapshot opened this time is closed when released.
    /// </summary>
    private sealed class BuildContext : IDisposable
    {
        /// <summary>
        /// This option has been fixed.
        /// </summary>
        public PuloniaTaskBuildOptions Options { get; }
        /// <summary>
        /// This time the token is cancelled.
        /// </summary>
        public CancellationToken Cancellation { get; }
        /// <summary>
        /// The number of expanded nodes.
        /// </summary>
        public int NodeCount { get; set; }
        /// <summary>
        /// Fixed plan this time.
        /// </summary>
        public Dictionary<string, PuloniaTaskPlan> Plans { get; } = new(StringComparer.Ordinal);
        /// <summary>
        /// Serialized copy of the plan.
        /// </summary>
        public Dictionary<string, string> PlanJson { get; } = new(StringComparer.Ordinal);
        /// <summary>
        /// Fixed setting plan this time.
        /// </summary>
        public Dictionary<string, PuloniaSettingsProfile> Profiles { get; } = new(StringComparer.Ordinal);
        /// <summary>
        /// A serialized copy of the settings scheme.
        /// </summary>
        public Dictionary<string, string> ProfileJson { get; } = new(StringComparer.Ordinal);
        /// <summary>
        /// Pinned local resource fingerprint, indexed by full path.
        /// </summary>
        public Dictionary<string, string> ResourceHashes { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Pinned repository resource fingerprints, indexed by repository, revision, relative path, and type.
        /// </summary>
        public Dictionary<(string Repository, string Revision, string Path, string Type), string> RepositoryVersions { get; } = new();
        /// <summary>
        /// The fixed snapshots that are to be opened this time will be reused by warehouse and revision, and will be released uniformly after the preparation is completed.
        /// </summary>
        public Dictionary<(string Repository, string Revision), ScriptRepositorySnapshot> Snapshots { get; } = new();
        /// <summary>
        /// This fixed directory list will not be re-enumerated for repeated references.
        /// </summary>
        public Dictionary<(string Path, string Pattern, bool Recursive), string[]> DirectoryFiles { get; } = new();
        /// <summary>
        /// The consumed call covers the address.
        /// </summary>
        public HashSet<string> UsedCallOverrides { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Establish independent preparation context.
        /// </summary>
        public BuildContext(PuloniaTaskBuildOptions options, CancellationToken cancellation)
        {
            Options = options;
            Cancellation = cancellation;
        }

        /// <summary>
        /// Release all fixed snapshots opened during this preparation; the preparation results do not hold snapshot references.
        /// </summary>
        public void Dispose()
        {
            foreach (var snapshot in Snapshots.Values)
                snapshot.Dispose();
            Snapshots.Clear();
        }
    }
}
