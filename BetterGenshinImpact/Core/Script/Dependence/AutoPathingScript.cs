using System;
using System.Threading;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class AutoPathingScript
{
    private object? _config = null;
    private string _rootPath;
    private readonly LimitedFile _autoPathingFile;

    /// <summary>Pulonia Source confirmed; continue to use original user directory if empty. </summary>
    private readonly ScriptRepositoryResourceContext? _repositoryResources;

    /// <summary>
    /// Cancellation token for the current script execution.
    /// </summary>
    private readonly CancellationToken _ct;

    /// <summary>
    /// The running environment used by this script is handed over to PathExecutor when executing the route.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, handed to PathExecutor when executing the route (different from the team configuration _config passed in by the script)
    /// </summary>
    private readonly AllConfig _allConfig;

    /// <summary>
    /// Create an automatic pathfinding script host.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="allConfig">Configure root </param>
    /// <param name="rootPath">Script working directory</param>
    /// <param name="config">The team configuration (PathingPartyConfig) used by the script, can be empty</param>
    /// <param name="ct">Cancellation token for the current script execution</param>
    /// <param name="repositoryResources">Pulonia has confirmed the source; if empty, the original user directory will be used </param>
    public AutoPathingScript(GameRuntime runtime, AllConfig allConfig, string rootPath, object? config, CancellationToken ct,
        ScriptRepositoryResourceContext? repositoryResources = null)
    {
        _runtime = runtime;
        _allConfig = allConfig;
        _config = config;
        _rootPath = rootPath;
        _ct = ct;
        _repositoryResources = repositoryResources;
        _autoPathingFile = new LimitedFile(Global.Absolute(@"User\AutoPathing"));
    }

    public async Task<bool> Run(string json)
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        var task = PathingTask.BuildFromJson(json);
        var pathExecutor = new PathExecutor(_runtime, _allConfig, _ct);
        if (_config != null && _config is PathingPartyConfig patyConfig)
        {
            pathExecutor.PartyConfig = patyConfig;
        }

        // JS still returns bool to the outside world, and the success semantics uniformly read the results of this route and do not read the executor member status.
        var result = await pathExecutor.Pathing(task);
        _ct.ThrowIfCancellationRequested();
        return result.IsSuccess;
    }

    public async Task<bool> RunFile(string path)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        var json = await new LimitedFile(_rootPath).ReadText(path);
        return await Run(json);
    }

    /// <summary>
    /// Get files from subscribed content
    /// </summary>
    /// <param name="path">Get file </param> in the `\User\AutoPathing` directory
    /// <remarks>Pulonia maps to pathing/ of the script's confirmed repository version; fails explicitly when the resource is missing. </remarks>
    public async Task<bool> RunFileFromUser(string path)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        // Pulonia no longer automatically subscribes to routes; internal calls read the same confirmed source version as the top-level task.
        var json = _repositoryResources is null ? await AutoPathingFile.ReadText(path)
            : await Task.Run(() => _repositoryResources.ReadPathingText(path), _ct);
        return await Run(json);
    }

    /// <summary>
    /// Determine whether the path in the AutoPathing directory exists
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoPathing </param>
    /// Returns true if <returns> exists, otherwise returns false </returns>
    public bool IsExists(string subPath) => _repositoryResources is null ? AutoPathingFile.IsExists(subPath)
        : _repositoryResources.IsPathingFile(subPath) || _repositoryResources.IsPathingDirectory(subPath);

    /// <summary>
    /// Determine whether the path in the AutoPathing directory is a file
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoPathing </param>
    /// <returns> returns true if the file is a file, otherwise returns false </returns>
    public bool IsFile(string subPath) => _repositoryResources?.IsPathingFile(subPath) ?? AutoPathingFile.IsFile(subPath);

    /// <summary>
    /// Determine whether the path under the AutoPathing directory is a folder
    /// </summary>
    /// <param name="subPath"> Path relative to User\AutoPathing </param>
    /// <returns> is a folder and returns true, otherwise it returns false </returns>
    public bool IsFolder(string subPath) => _repositoryResources?.IsPathingDirectory(subPath) ?? AutoPathingFile.IsFolder(subPath);

    /// <summary>
    /// Read the contents of the specified folder in the AutoPathing directory (non-recursive)
    /// If the directory does not exist, an empty array will be returned and the directory will not be automatically created.
    /// </summary>
    /// <param name="subPath">The subdirectory path relative to User\AutoPathing. The default is relative to the root directory </param>
    /// <returns>The relative path array of all files and folders in the folder, and an empty array is returned in case of error</returns>
    /// <remarks>Pulonia queries the confirmed warehouse version; an exception is thrown when the context directory is missing. </remarks>
    public string[] ReadPathSync(string subPath = "./") => _repositoryResources?.ReadPathingDirectory(subPath) ?? AutoPathingFile.ReadPathSync(subPath);

    /// <summary>
    /// Read the text content of the specified file in the AutoPathing directory
    /// </summary>
    /// <param name="subPath">File path </param> relative to User\AutoPathing
    /// <returns>File text content, if the reading fails, an empty string is returned </returns>
    /// <remarks>Pulonia reads the confirmed warehouse version; throws an exception if the context file is missing. </remarks>
    public string ReadTextSync(string subPath) => _repositoryResources?.ReadPathingText(subPath) ?? AutoPathingFile.ReadTextSync(subPath);

    /// <summary>
    /// LimitedFile instance for manipulating AutoPathing directories
    /// </summary>
    private LimitedFile AutoPathingFile => _autoPathingFile;
}
