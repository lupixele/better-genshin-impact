using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Create task nodes according to the input of the new task form: merge default value verification parameters, fixed resource versions, and generate single resources, directory references, or expanded task trees.
/// Resource fingerprints are uniformly calculated by <see cref="PuloniaTaskResourceFingerprint"/>; this class has nothing to do with the interface and can be directly unit tested.
/// </summary>
/// <remarks>
/// ConfigureAwait(false) is not used for internal waiting: progress callbacks and continuations return to the caller's synchronization context, and the interface can directly update the status text.
/// </remarks>
public sealed class PuloniaTaskCreationService
{
    /// <summary>
    /// Only JSON resources are collected when adding directories in batches.
    /// </summary>
    private const string DirectoryResourcePattern = "*.json";

    /// <summary>
    /// Prompt when there are no resources to add in the directory.
    /// </summary>
    private const string EmptyDirectoryMessage = "There are no JSON resources to add in the selected directory.";

    /// <summary>
    /// Provides local directory enumeration and warehouse read storage.
    /// </summary>
    private readonly PuloniaTaskResourceCatalog _resourceCatalog;

    /// <summary>
    /// Create a service using the resource directory shared by the pop-up window.
    /// </summary>
    public PuloniaTaskCreationService(PuloniaTaskResourceCatalog resourceCatalog)
    {
        _resourceCatalog = resourceCatalog ?? throw new ArgumentNullException(nameof(resourceCatalog));
    }

    /// <summary>
    /// Whether the selected resources are added in batches by directory; only the map tracking route directory and recording directory are supported, and the JS project directory is processed as a single resource.
    /// </summary>
    public static bool IsDirectoryImport(string? taskType, PuloniaTaskResourceDescriptor? resource)
        => resource?.IsDirectory == true && taskType is "pathing" or "keymouse";

    /// <summary>
    /// Verify parameters and establish the final task node; warehouse resources retain the selected version first, and then generate references after success. The plan will not save unreserved resources.
    /// </summary>
    /// <param name="request">The name, capabilities, resources and explicit parameters collected by the form. </param>
    /// <param name="reportProgress">Callback item by item (current serial number, total number) when expanding the directory, called before fixing the version of the item. </param>
    /// <exception cref="PuloniaTaskValidationException">The merged parameters do not comply with the capability schema. </exception>
    /// <exception cref="FormatException">The required parameter is empty, or there are no resources that can be added in the directory. </exception>
    public async Task<PuloniaTask> BuildAsync(PuloniaTaskCreationRequest request, Action<int, int>? reportProgress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        // 1. The node only saves the changes relative to the default value. During verification, the effective parameters are obtained according to the merging method at runtime.
        ValidateParameters(request.Definition, request.Overrides);

        // 2. Resource-less tasks such as Shell and in-process C# only save names and explicit parameters.
        if (request.Resource is not { } resource)
        {
            return new PuloniaTask
            {
                Name = request.Name,
                TaskType = request.Definition.TaskType,
                Parameters = TaskParameters(request),
                Settings = SharedSettings(request)
            };
        }

        // 3. Map tracking and JS resources come from the warehouse index; the remaining resources (currently recording and playback) come from the local resource directory
        return resource.Resource is { } reference
            ? await BuildRepositoryTaskAsync(request, reference, IsDirectoryImport(request.Definition.TaskType, resource), reportProgress)
            : await BuildLocalTaskAsync(request, resource, reportProgress);
    }

    /// <summary>
    /// After merging the capability default values ​​and explicit parameters, they are verified according to the Schema, and then non-empty constraints that cannot be expressed by the Schema subset are added.
    /// </summary>
    private static void ValidateParameters(PuloniaTaskDefinition definition, JObject overrides)
    {
        var effectiveParameters = (JObject)definition.DefaultParameters.DeepClone();
        foreach (var property in overrides.Properties())
            effectiveParameters[property.Name] = property.Value.DeepClone();
        PuloniaTaskValidator.ValidateParameters(effectiveParameters, definition.ParameterSchema, "task/parameters");

        var requiredKey = definition.TaskType switch { "shell" => "file_name", "csharp" => "operation", _ => null };
        if (requiredKey is not null && string.IsNullOrWhiteSpace(effectiveParameters.Value<string>(requiredKey)))
            throw new FormatException($"'{PuloniaTaskFieldNames.GetDisplayName(requiredKey)}' cannot be empty.");
    }

    /// <summary>
    /// Build single file nodes, directory references, or expanded task trees for local resources.
    /// </summary>
    private async Task<PuloniaTask> BuildLocalTaskAsync(PuloniaTaskCreationRequest request,
        PuloniaTaskResourceDescriptor resource, Action<int, int>? reportProgress)
    {
        var definition = request.Definition;
        if (!IsDirectoryImport(definition.TaskType, resource))
        {
            // The local index only provides recording and playback files and directories, and directories are all added in batches; JS project directories only come from the warehouse, and local directory fingerprints are no longer used.
            return new PuloniaTask
            {
                Name = request.Name,
                TaskType = definition.TaskType,
                Path = resource.RelativePath,
                ResourceVersion = await PuloniaTaskResourceFingerprint.ComputeFileVersionAsync(resource.FullPath),
                Parameters = TaskParameters(request),
                Settings = SharedSettings(request)
            };
        }

        var files = await _resourceCatalog.GetDirectoryFilesAsync(resource.FullPath, DirectoryResourcePattern,
            request.IncludeSubdirectories);
        if (files.Count == 0)
            throw new FormatException(EmptyDirectoryMessage);

        if (request.DirectoryImportMode == PuloniaTaskDirectoryImportMode.Reference)
        {
            var reference = new PuloniaTask
            {
                Name = request.Name,
                TaskType = "group",
                Source = new PuloniaTaskSource
                {
                    Kind = "directory",
                    Path = resource.FullPath,
                    TaskType = definition.TaskType,
                    Recursive = request.IncludeSubdirectories,
                    Version = await PuloniaTaskResourceFingerprint.ComputeDirectoryVersionAsync(resource.FullPath, files)
                }
            };
            ApplyReferenceSettings(reference, request);
            return reference;
        }

        var group = CreateExpandedGroup(request);
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            reportProgress?.Invoke(index + 1, files.Count);
            var leaf = new PuloniaTask
            {
                Name = Path.GetFileNameWithoutExtension(file),
                TaskType = definition.TaskType,
                Path = Path.GetRelativePath(definition.ResourceBaseDirectory!, file),
                ResourceVersion = await PuloniaTaskResourceFingerprint.ComputeFileVersionAsync(file),
                Parameters = TaskParameters(request)
            };
            AddExpandedLeaf(group, request.DirectoryImportMode, Path.GetRelativePath(resource.FullPath, file), leaf);
        }
        return group;
    }

    /// <summary>
    /// Establish task nodes for warehouse resources: first retain the selected version, and then calculate fingerprints consistent with run preparation and update checks on the fixed snapshot.
    /// The directory list is shared with the sequence and operation preparation. After confirmation, the content will not be judged to be changed due to different enumeration methods.
    /// </summary>
    private async Task<PuloniaTask> BuildRepositoryTaskAsync(PuloniaTaskCreationRequest request,
        ScriptResourceReference reference, bool isDirectoryImport, Action<int, int>? reportProgress)
    {
        var repositories = _resourceCatalog.Repositories;
        var definition = request.Definition;
        var taskType = definition.TaskType;
        await repositories.RetainAsync(reference, taskType);
        using var snapshot = await repositories.OpenApprovedAsync(reference);
        if (!isDirectoryImport)
        {
            var version = await Task.Run(() => PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot,
                reference.RelativePath, taskType));
            return new PuloniaTask
            {
                Name = request.Name,
                TaskType = taskType,
                Resource = reference,
                ResourceVersion = version,
                Parameters = TaskParameters(request),
                Settings = SharedSettings(request)
            };
        }

        var recursive = request.IncludeSubdirectories;
        var files = await Task.Run(() => ScriptRepositoryStore.ListDirectoryResources(snapshot, reference.RelativePath, recursive));
        if (files.Count == 0)
            throw new FormatException(EmptyDirectoryMessage);
        if (request.DirectoryImportMode == PuloniaTaskDirectoryImportMode.Reference)
        {
            var version = await Task.Run(() => PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot,
                reference.RelativePath, taskType, recursive, directory: true));
            var directoryReference = new PuloniaTask
            {
                Name = request.Name,
                TaskType = "group",
                Source = new PuloniaTaskSource
                {
                    Kind = "directory",
                    Resource = reference,
                    TaskType = taskType,
                    Recursive = recursive,
                    Version = version
                }
            };
            ApplyReferenceSettings(directoryReference, request);
            return directoryReference;
        }

        var group = CreateExpandedGroup(request);
        for (var index = 0; index < files.Count; index++)
        {
            var relative = files[index];
            reportProgress?.Invoke(index + 1, files.Count);
            var child = reference.WithPath(reference.RelativePath + "/" + relative);
            var leaf = new PuloniaTask
            {
                Name = Path.GetFileNameWithoutExtension(relative),
                TaskType = taskType,
                Resource = child,
                ResourceVersion = await Task.Run(() => PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot,
                    child.RelativePath, taskType)),
                Parameters = TaskParameters(request)
            };
            AddExpandedLeaf(group, request.DirectoryImportMode, relative, leaf);
        }
        return group;
    }

    /// <summary>
    /// Establish the root group used to expand the directory: items belonging to shared settings in the form are written on the root group and inherited by all subtasks; task parameters are written on each subtask.
    /// </summary>
    private static PuloniaTask CreateExpandedGroup(PuloniaTaskCreationRequest request)
        => new() { Name = request.Name, TaskType = "group", Settings = SharedSettings(request) };

    /// <summary>
    /// Tasks expanded by directory references can only inherit shared settings, and explicit settings in the form are written on the reference group; task parameters that cannot be expressed are explicitly rejected.
    /// </summary>
    /// <exception cref="FormatException">There are task parameters in the form that are not part of the shared settings. </exception>
    private static void ApplyReferenceSettings(PuloniaTask reference, PuloniaTaskCreationRequest request)
    {
        var parameters = TaskParameters(request);
        if (parameters.Count > 0)
            throw new FormatException("Directory references cannot save task parameters:" + string.Join("、", parameters.Properties()
                .Select(property => PuloniaTaskFieldNames.GetDisplayName(property.Name))) + ". Please add using expanded method instead.");
        reference.Settings = SharedSettings(request);
    }

    /// <summary>
    /// Task parameters in the form's explicit settings that belong only to this task (top-level parameters not overridden by shared settings).
    /// </summary>
    private static JObject TaskParameters(PuloniaTaskCreationRequest request)
    {
        var shared = request.Definition.SettingBindings.Values.ToHashSet(StringComparer.Ordinal);
        return new JObject(request.Overrides.Properties().Where(property => !shared.Contains(property.Name))
            .Select(property => new JProperty(property.Name, property.Value.DeepClone())));
    }

    /// <summary>
    /// For items belonging to shared settings in the form's explicit settings, the shared settings of the node itself are written according to the setting item ID.
    /// Only the setting items whose parameter path is the top-level parameter name are processed; nested object parameters do not appear in the creation form.
    /// </summary>
    private static JObject SharedSettings(PuloniaTaskCreationRequest request)
    {
        var keyByPath = request.Definition.SettingBindings.ToDictionary(item => item.Value, item => item.Key, StringComparer.Ordinal);
        return new JObject(request.Overrides.Properties()
            .Where(property => keyByPath.ContainsKey(property.Name))
            .Select(property => new JProperty(keyByPath[property.Name], property.Value.DeepClone())));
    }

    /// <summary>
    /// Put the expanded leaf tasks in the adding method: put them directly into the root group in the flat method, and create subgroups according to relative directories in the structured method.
    /// </summary>
    /// <param name="rootGroup">Select the root group </param> corresponding to the directory
    /// <param name="mode">How to add directory</param>
    /// <param name="relativeFile">The file path relative to the selected directory, either forward slash or backslash can be used</param>
    /// <param name="leaf">Leaf tasks to be placed</param>
    private static void AddExpandedLeaf(PuloniaTask rootGroup, PuloniaTaskDirectoryImportMode mode,
        string relativeFile, PuloniaTask leaf)
    {
        if (mode == PuloniaTaskDirectoryImportMode.Flat)
        {
            rootGroup.Children.Add(leaf);
            return;
        }

        // Path.GetDirectoryName will unify forward slashes as the current system delimiter.
        var relativeDirectory = Path.GetDirectoryName(relativeFile);
        var parent = rootGroup;
        if (!string.IsNullOrWhiteSpace(relativeDirectory) && relativeDirectory != ".")
        {
            foreach (var segment in relativeDirectory.Split(Path.DirectorySeparatorChar,
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var childGroup = parent.Children.FirstOrDefault(child => child.TaskType == "group"
                                                                         && child.Name == segment);
                if (childGroup is null)
                {
                    childGroup = new PuloniaTask { Name = segment, TaskType = "group" };
                    parent.Children.Add(childGroup);
                }
                parent = childGroup;
            }
        }
        parent.Children.Add(leaf);
    }
}
