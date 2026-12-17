using BetterGenshinImpact.Core.Config;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.Core.Script.Dependence;
using Microsoft.ClearScript.JavaScript;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.Core.Script.Project;

public class ScriptProject
{
    /// <summary>Pulonia Fixed source resource context; traditional script entry is empty. </summary>
    private readonly ScriptRepositoryResourceContext? _repositoryResources;
    public string ProjectPath { get; set; }
    public string ManifestFile { get; set; }

    public Manifest Manifest { get; set; }

    public string FolderName { get; set; }

    /// <summary> Use the original User/JsScript root directory to create the project and retain the old call entry. </summary>
    public ScriptProject(string folderName) : this(folderName, Global.ScriptPath())
    {
    }

    /// <summary>Create the project in the resource or working directory that has been verified by the caller and inherit the fixed source context. </summary>
    public ScriptProject(string folderName, string baseDirectory, ScriptRepositoryResourceContext? repositoryResources = null)
    {
        FolderName = folderName;
        ProjectPath = Path.GetFullPath(Path.Combine(baseDirectory, folderName));
        _repositoryResources = repositoryResources;
        if (!Directory.Exists(ProjectPath))
        {
            throw new DirectoryNotFoundException("Scripts folder does not exist:" + ProjectPath);
        }

        ManifestFile = Path.GetFullPath(Path.Combine(ProjectPath, "manifest.json"));
        if (!File.Exists(ManifestFile))
        {
            throw new FileNotFoundException("The manifest.json file does not exist. Please confirm that this script is a JS script type." + ManifestFile);
        }

        Manifest = Manifest.FromJson(File.ReadAllText(ManifestFile));
        Manifest.Validate(ProjectPath);
    }

    public ScrollViewer? LoadSettingUi(dynamic context)
    {
        var settingItems = Manifest.LoadSettingItems(ProjectPath);
        if (settingItems.Count == 0)
        {
            return null;
        }

        var stackPanel = new StackPanel
        {
            Margin = new Thickness(0, 0, 20, 0) // Make room for the scroll bar on the right
        };
        foreach (var item in settingItems)
        {
            var controls = item.ToControl(context);
            foreach (var control in controls)
            {
                stackPanel.Children.Add(control);
            }
        }

        var scrollViewer = new ScrollViewer
        {
            Content = stackPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 350 // Set maximum height
        };

        return scrollViewer;
    }

    /// <summary>
    /// Configure root. ScriptProject is directly new by the interface and Pulonia. No creator can pass in the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// Create and initialize a separate V8 engine for this script execution.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script. </param>
    /// <param name="partyConfig">The team configuration used by the script. </param>
    /// <param name="ct">Cancellation token for this script execution. </param>
    private V8ScriptEngine BuildScriptEngine(GameRuntime runtime, PathingPartyConfig? partyConfig, CancellationToken ct)
    {
        V8ScriptEngine engine = new V8ScriptEngine(V8ScriptEngineFlags.UseCaseInsensitiveMemberBinding | V8ScriptEngineFlags.EnableTaskPromiseConversion);
        try
        {
            // packages dependencies and resource overloading
            var loader = new PackageDocumentLoader(ProjectPath);
            engine.DocumentSettings.Loader = loader;

            // Add packages to search path
            var libraries = new HashSet<string>(Manifest.Library ?? Array.Empty<string>())
            {
                ".",
                "./packages"
            };

            var libraryList = libraries.ToList();

            EngineExtend.InitHost(engine, runtime, Config, ProjectPath, libraryList.ToArray(), partyConfig, ct, _repositoryResources);
            return engine;
        }
        catch
        {
            // When initializing the host or package loader fails, engines that have not yet been handed over to the execution entry must also be released.
            engine.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Execute the current JS project using the runtime environment and cancellation token provided by the caller.
    /// </summary>
    /// <param name="runtime">The running environment used by this script to run, and all host objects are bound to it. </param>
    /// <param name="context">Script settings object, exposed to scripts as settings. </param>
    /// <param name="partyConfig">The team configuration used by the script. </param>
    /// <param name="ct">Cancellation token for this script execution. </param>
    public async Task ExecuteAsync(GameRuntime runtime, dynamic? context, PathingPartyConfig? partyConfig, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The default value of the game size (1920x1080) is provided by the newly created GlobalMethod instance of each engine, and there is no need to reset the shared static state.
        // Load code
        var code = await LoadCode(ct);
        await ScriptExecution.ExecuteAsync(token => BuildScriptEngine(runtime, partyConfig, token), engine =>
        {
            ct.ThrowIfCancellationRequested();

            // Parse script files using custom loader
            var loader = (PackageDocumentLoader)engine.DocumentSettings.Loader;

            if (context != null)
            {
                // Write the content of the configuration
                engine.AddHostObject("settings", context);
            }

            bool useModule = Manifest.Library.Length != 0 ||
                             code.Contains("import ", StringComparison.Ordinal) ||
                             code.Contains("export ", StringComparison.Ordinal);

            if (useModule)
            {
                // Clear Document cache
                DocumentLoader.Default.DiscardCachedDocuments();

                string mainScriptPath = Path.Combine(ProjectPath, Manifest.Main);
                string runtimeCode = loader.RewriteScriptCode(code, mainScriptPath);
                
                var documentInfo = new DocumentInfo(new Uri(mainScriptPath)) { Category = ModuleCategory.Standard };
                return engine.Evaluate(documentInfo, runtimeCode);
            }
            else
            {
                return engine.Evaluate(code);
            }
        }, ct).ConfigureAwait(false);
    }

    public async Task<string> LoadCode(CancellationToken ct = default)
    {
        var code = await File.ReadAllTextAsync(Path.Combine(ProjectPath, Manifest.Main), ct);
        if (string.IsNullOrEmpty(code))
        {
            throw new FileNotFoundException("main js is empty.");
        }

        return code;
    }

}
