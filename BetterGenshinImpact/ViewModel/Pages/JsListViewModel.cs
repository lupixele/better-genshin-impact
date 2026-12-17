using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Service.Interface;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.View.Controls.Drawer;
using BetterGenshinImpact.View.Controls.Markdown;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.ViewModel.Message;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Web.WebView2.Wpf;
using Wpf.Ui;
using Wpf.Ui.Violeta.Controls;
using Button = Wpf.Ui.Controls.Button;
using StackPanel = Wpf.Ui.Controls.StackPanel;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class JsListViewModel : ViewModel
{
    private readonly ILogger<JsListViewModel> _logger = App.GetLogger<JsListViewModel>();
    private readonly string scriptPath = Global.ScriptPath();

    [ObservableProperty] private ObservableCollection<ScriptProject> _scriptItems = [];

    private readonly IScriptService _scriptService;

    public AllConfig Config { get; set; }

    public DrawerViewModel DrawerVm { get; } = new DrawerViewModel();

    private WebView2? _webView2;

    private WebpagePanel? _mdWebpagePanel;

    private TaskCompletionSource<bool>? _navigationCompletionSource;
    private const int NavigationTimeoutMs = 10000; // 10 seconds timeout
    
    [ObservableProperty] 
    private ScriptProject? _selectedScriptProject;
    
    [ObservableProperty]
    private bool _isRightClickSelection;

    public JsListViewModel(IScriptService scriptService, IConfigService configService)
    {
        _scriptService = scriptService;
        Config = configService.Get();

        // Register for news
        WeakReferenceMessenger.Default.Register<RefreshDataMessage>(this, (r, m) => InitScriptListViewData());
    }

    private void InitScriptListViewData()
    {
        ScriptItems.Clear();
        var directoryInfos = LoadScriptFolder(scriptPath);
        foreach (var f in directoryInfos)
        {
            try
            {
                ScriptItems.Add(new ScriptProject(f.Name));
            }
            catch (Exception e)
            {
                Toast.Warning($"Script {f.Name} failed to load: {e.Message}");
            }
        }
    }

    private IEnumerable<DirectoryInfo> LoadScriptFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var di = new DirectoryInfo(folder);

        return di.GetDirectories();
    }

    public override void OnNavigatedTo()
    {
        InitScriptListViewData();
    }

    [RelayCommand]
    public void OnOpenScriptsFolder()
    {
        Process.Start("explorer.exe", scriptPath);
    }

    [RelayCommand]
    public void OnOpenScriptProjectFolder(ScriptProject? item)
    {
        Process.Start("explorer.exe", item == null ? scriptPath : item.ProjectPath);
    }

    [RelayCommand]
    public async Task OnStartRun(ScriptProject? item)
    {
        if (item == null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(item.Manifest.SettingsUi) || !string.IsNullOrEmpty(item.Manifest.SettingsHtml))
        {
            Toast.Information("This script has configuration. If it is not configured, it may not run properly. It is recommended to add it to the [Scheduler] and right-click to modify the configuration before use!");
            _logger.LogWarning("This script has configuration and may not be run directly from the script interface. It is recommended to add it to the [Scheduler] and right-click to modify the configuration before use!");
        }

        await new TaskRunner().RunThreadAsync((runtime, ct) =>
            _scriptService.RunMulti(runtime, [new ScriptGroupProject(item)], null, ct));
    }

    [RelayCommand]
    public void OnRefresh(ScriptProject? item)
    {
        InitScriptListViewData();
    }

    [RelayCommand]
    public async Task OnDeleteScript(ScriptProject? item)
    {
        if (item == null)
        {
            return;
        }

        // Show confirmation dialog
        var messageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Delete confirmation",
            Content = $"Are you sure you want to delete script \'{item.Manifest.Name}\'? \n\nThis operation will permanently delete the script folder and all its contents and cannot be recovered!",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        WindowHelper.CenterOnVisibleOwner(messageBox);

        var result = await messageBox.ShowDialogAsync();
        if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
        {
            try
            {
                // Delete scripts folder
                if (Directory.Exists(item.ProjectPath))
                {
                    Directory.Delete(item.ProjectPath, true);
                    Toast.Success($"Deleted script: {item.Manifest.Name}");
                    _logger.LogInformation("Deleted script: {Name} ({Path})", item.Manifest.Name, item.ProjectPath);
                    
                    // Refresh list
                    InitScriptListViewData();
                }
                else
                {
                    Toast.Warning("Script directory does not exist");
                }
            }
            catch (Exception ex)
            {
                Toast.Error($"Delete script failed: {ex.Message}");
                _logger.LogError(ex, "Delete script failed");
            }
        }
    }

    [RelayCommand]
    public void OnGoToJsScriptUrl()
    {
        Process.Start(new ProcessStartInfo("https://www.bettergi.com/feats/autos/jsscript.html")
            { UseShellExecute = true });
    }

    [RelayCommand]
    public void OnOpenLocalScriptRepo()
    {
        Config.ScriptConfig.ScriptRepoHintDotVisible = false;
        ScriptRepoUpdater.Instance.OpenScriptRepoWindow();
    }

    [RelayCommand]
    private void SetRightClickSelection(string isRightClick)
    {
        IsRightClickSelection = "True".Equals(isRightClick, StringComparison.OrdinalIgnoreCase);
    }
    
    [RelayCommand]
    private void OpenScriptDetailDrawer(object? scriptItem)
    {
        if (scriptItem == null || IsRightClickSelection)
        {
            return;
        }

        if (scriptItem is ScriptProject scriptProject)
        {
            // Check if README.md or other md files exist
            var mdFilePath = FindMdFilePath(scriptProject);

            // Set drawer position and size
            DrawerVm.DrawerPosition = DrawerPosition.Right;

            if (!string.IsNullOrEmpty(mdFilePath))
            {
                DrawerVm.DrawerWidth = 450;
                // Register the event before the drawer is closed - simplified processing, no need for WebView2 related logic
                DrawerVm.SetDrawerClosingAction(_ => { });
                DrawerVm.setDrawerOpenedAction(() =>
                {
                    SelectedScriptProject = null;
                });
            }
            else
            {
                DrawerVm.SetDrawerClosingAction(_ => { });
                DrawerVm.setDrawerOpenedAction(() =>
                {
                    SelectedScriptProject = null;
                });
                DrawerVm.DrawerWidth = 300;
            }

            // Create content to display in the drawer
            var content = CreateScriptDetailContent(scriptProject, mdFilePath);

            // open drawer
            DrawerVm.OpenDrawer(content);
        }
    }

    private object CreateScriptDetailContent(ScriptProject scriptProject, string? mdFilePath)
    {
        // Create a control that displays script details
        var border = new Border
        {
            //Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
            Padding = new Thickness(20),
            CornerRadius = new CornerRadius(8)
        };
        border.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");


        // Use Grid instead of StackPanel for better layout control
        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // title line
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content lines, occupying the remaining space

        border.Child = mainGrid;

        // Add title
        var titleTextBlock = new TextBlock
        {
            Text = scriptProject.Manifest.Name,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(titleTextBlock, 0);
        mainGrid.Children.Add(titleTextBlock);

        // If the md file is found, use MarkdownView to display it
        if (!string.IsNullOrEmpty(mdFilePath))
        {
            var markdownView = new MarkdownView
            {
                FilePath = mdFilePath,
                PresentationDelay = TimeSpan.FromMilliseconds(250),
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 10, 0, 0),
                LinkNavigationMode = MarkdownLinkNavigationMode.SystemDefault
            };

            Grid.SetRow(markdownView, 1);
            mainGrid.Children.Add(markdownView);
        }
        else
        {
            // Display script basic information - use StackPanel to wrap multiple TextBlocks
            var contentPanel = new StackPanel
            {
                Margin = new Thickness(0, 10, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };

            contentPanel.Children.Add(new TextBlock
            {
                Text = $"Version: {scriptProject.Manifest.Version}",
                Margin = new Thickness(0, 0, 0, 10)
            });

            contentPanel.Children.Add(new TextBlock
            {
                Text = scriptProject.Manifest.Description,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 15)
            });

            Grid.SetRow(contentPanel, 1);
            mainGrid.Children.Add(contentPanel);
        }

        // Add action button
        // var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal };
        //
        // var runButton = new Button
        // {
        //     Content = "Execute script",
        //     Margin = new Thickness(0, 0, 10, 0)
        // };
        // runButton.Click += async (s, e) => await OnStartRun(script);
        // buttonPanel.Children.Add(runButton);
        //
        // var openFolderButton = new Button { Content = "打开目录" };
        // openFolderButton.Click += (s, e) => OnOpenScriptProjectFolder(script);
        // buttonPanel.Children.Add(openFolderButton);

        // panel.Children.Add(buttonPanel);

        return border;
    }

    private static string? FindMdFilePath(ScriptProject script)
    {
        string[] possibleMdFiles = { "README.md", "readme.md" };
        string? mdFilePath = null;

        foreach (var mdFile in possibleMdFiles)
        {
            string fullPath = Path.Combine(script.ProjectPath, mdFile);
            if (File.Exists(fullPath))
            {
                mdFilePath = fullPath;
                break;
            }
        }

        return mdFilePath;
    }
}
