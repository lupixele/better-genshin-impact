using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Ui;
using WindowHelper = BetterGenshinImpact.Helpers.Ui.WindowHelper;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls.Drawer;
using BetterGenshinImpact.View.Controls.Markdown;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.View.Pages.View;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Message;
using BetterGenshinImpact.ViewModel.Pages.View;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Wpf;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Wpf.Ui.Violeta.Controls;
using Wpf.Ui.Violeta.Win32;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class MapPathingViewModel : ViewModel
{
    private readonly ILogger<MapPathingViewModel> _logger = App.GetLogger<MapPathingViewModel>();
    public static readonly string PathJsonPath = Global.Absolute(@"User\AutoPathing");

    [ObservableProperty] private ObservableCollection<FileTreeNode<PathingTask>> _treeList = [];

    [ObservableProperty] private FileTreeNode<PathingTask>? _selectNode;

    [ObservableProperty]
    private bool _isRightClickSelection;

    private MapPathingDevWindow? _mapPathingDevWindow;
    private readonly IScriptService _scriptService;

    public AllConfig Config { get; set; }

    // Add drawer ViewModel
    public DrawerViewModel DrawerVm { get; } = new DrawerViewModel();

    /// <inheritdoc/>
    public MapPathingViewModel(IScriptService scriptService, IConfigService configService)
    {
        _scriptService = scriptService;
        Config = configService.Get();
        WeakReferenceMessenger.Default.Register<RefreshDataMessage>(this, (r, m) => InitScriptListViewData());

        IconManager.CacheExcludeExtensions = [".ico"];
    }

    private void InitScriptListViewData()
    {
        TreeList.Clear();
        var root = FileTreeNodeHelper.LoadDirectory<PathingTask>(PathJsonPath);
        // Loop to write root.Children
        foreach (var item in root.Children)
        {
            SetIconForNodeAndChildren(item);
            TreeList.Add(item);
        }
    }

    private void SetIconForNodeAndChildren(FileTreeNode<PathingTask> node)
    {
        if (!string.IsNullOrEmpty(node.FilePath) && File.Exists(Path.Combine(node.FilePath, "icon.ico")))
        {
            node.IconFilePath = Path.Combine(node.FilePath, "icon.ico");
        }
        else
        {
            node.IconFilePath = node.FilePath;
        }

        foreach (var child in node.Children)
        {
            SetIconForNodeAndChildren(child);
        }
    }

    public override void OnNavigatedTo()
    {
        InitScriptListViewData();
    }

    [RelayCommand]
    public void OnOpenScriptsFolder()
    {
        if (!Directory.Exists(PathJsonPath))
        {
            Directory.CreateDirectory(PathJsonPath);
        }

        Process.Start("explorer.exe", PathJsonPath);
    }

    [RelayCommand]
    public void OnOpenScriptProjectFolder(ScriptProject? item)
    {
        if (item == null)
        {
            return;
        }

        Process.Start("explorer.exe", item.ProjectPath);
    }

    [RelayCommand]
    public async Task OnStart(FileTreeNode<PathingTask>? item)
    {
        // If no parameters are passed in, the selected node is used
        if (item == null)
        {
            item = SelectNode;
        }

        if (item == null)
        {
            return;
        }

        if (item.IsDirectory)
        {
            Toast.Warning("When performing multiple map tracking tasks, please use the scheduler function");
            return;
        }

        if (string.IsNullOrEmpty(item.FilePath))
        {
            return;
        }

        var fileInfo = new FileInfo(item.FilePath);
        var project = ScriptGroupProject.BuildPathingProject(fileInfo.Name, fileInfo.DirectoryName!);
        await new TaskRunner().RunThreadAsync((runtime, ct) => _scriptService.RunMulti(runtime, [project], null, ct));
    }

    [RelayCommand]
    public void OnOpenDevTools()
    {
        if (_mapPathingDevWindow == null || !_mapPathingDevWindow.IsVisible)
        {
            _mapPathingDevWindow = new MapPathingDevWindow();
            _mapPathingDevWindow.Closed += (s, e) => _mapPathingDevWindow = null;
            _mapPathingDevWindow.Show();
        }
        else
        {
            _mapPathingDevWindow.Activate();
        }
    }

    [RelayCommand]
    public async void OnOpenSettings()
    {
        // var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        // {
        //     Content = view,
        //     Title = "Map Tracking Configuration",
        //     CloseButtonText = "Close"
        // };
        //
        // await uiMessageBox.ShowDialogAsync();

        var vm = App.GetService<PathingConfigViewModel>();
        var view = new PathingConfigView(vm);
        view?.ShowDialog();
    }

    [RelayCommand]
    public void OnGoToPathingUrl()
    {
        Process.Start(new ProcessStartInfo("https://www.bettergi.com/feats/autos/pathing.html") { UseShellExecute = true });
    }

    [RelayCommand]
    public void OnRefresh()
    {
        InitScriptListViewData();
    }

    [RelayCommand]
    public async Task OnDelete(FileTreeNode<PathingTask>? item)
    {
        // If no parameters are passed in, the selected node is used
        if (item == null)
        {
            item = SelectNode;
        }

        if (item == null)
        {
            return;
        }

        if (string.IsNullOrEmpty(item.FilePath))
        {
            Toast.Warning("Unable to delete: invalid path");
            return;
        }

        // Determine the type of content to delete
        string itemType = item.IsDirectory ? "folder" : "document";
        string itemName = item.FileName ?? "Unknown item";

        // Show confirmation dialog
        var messageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Delete confirmation",
            Content = $"Are you sure you want to delete {itemType} \'{itemName}\'? \n\nThis operation will permanently delete the {itemType} and all its contents and cannot be restored!",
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
                if (item.IsDirectory)
                {
                    // delete directory
                    if (Directory.Exists(item.FilePath))
                    {
                        Directory.Delete(item.FilePath, true);
                        Toast.Success($"Deleted folder: {itemName}");
                        _logger.LogInformation("Deleted map tracking folder: {Name} ({Path})", itemName, item.FilePath);
                    }
                    else
                    {
                        Toast.Warning("Folder does not exist");
                    }
                }
                else
                {
                    // Delete files
                    if (File.Exists(item.FilePath))
                    {
                        File.Delete(item.FilePath);
                        Toast.Success($"Deleted files: {itemName}");
                        _logger.LogInformation("Deleted map tracking files: {Name} ({Path})", itemName, item.FilePath);
                    }
                    else
                    {
                        Toast.Warning("File does not exist");
                    }
                }

                // Refresh list
                InitScriptListViewData();
            }
            catch (Exception ex)
            {
                Toast.Error($"Delete failed: {ex.Message}");
                _logger.LogError(ex, "Failed to delete map tracking item");
            }
        }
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
    public void OnOpenPathingDetail()
    {
        var item = SelectNode;
        
        // If you right click, the drawer will not be opened.
        if (item == null || IsRightClickSelection)
        {
            return;
        }

        // If it is a directory, check if README.md exists
        string? mdFilePath = null;
        if (item.IsDirectory && !string.IsNullOrEmpty(item.FilePath))
        {
            mdFilePath = FindMdFilePath(item.FilePath);
        }

        // Set drawer position and size
        DrawerVm.DrawerPosition = DrawerPosition.Right;

        if (!string.IsNullOrEmpty(mdFilePath))
        {
            DrawerVm.DrawerWidth = 450;
        }
        else
        {
            DrawerVm.DrawerWidth = 350;
        }

        // Unified drawer event handling
        DrawerVm.SetDrawerClosingAction(_ => { });
        DrawerVm.setDrawerOpenedAction(() => { SelectNode = null; });

        // Create content to display in the drawer
        var content = CreatePathingDetailContent(item, mdFilePath);

        // open drawer
        if (content != null)
        {
            DrawerVm.OpenDrawer(content);
        }
    }

    private string? FindMdFilePath(string dirPath)
    {
        string[] possibleMdFiles = { "README.md", "readme.md" };

        foreach (var mdFile in possibleMdFiles)
        {
            string fullPath = Path.Combine(dirPath, mdFile);
            if (File.Exists(fullPath))
            {
                return fullPath;
            }
        }

        return null;
    }

    private object? CreatePathingDetailContent(FileTreeNode<PathingTask> node, string? mdFilePath = null)
    {
        // Create a control that displays route task details
        var border = new Border
        {
            //Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
            Padding = new Thickness(20),
            CornerRadius = new CornerRadius(8),
        };
        border.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");


        var mainGrid = new Grid();
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // title line
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Content lines, occupying the remaining space

        border.Child = mainGrid;

        // Add title
        var titleTextBlock = new TextBlock
        {
            Text = node.FileName,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10),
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
        else if (!node.IsDirectory && !string.IsNullOrEmpty(node.FilePath))
        {
            // If it is a file rather than a directory, show more details
            try
            {
                if (string.IsNullOrEmpty(node.Value?.Info.Description))
                {
                    return null;
                }

                var descriptionTextBlock = new TextBlock
                {
                    Text = $"{node.Value?.Info.Description}",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 10, 0, 0),
                    VerticalAlignment = VerticalAlignment.Stretch
                };
                Grid.SetRow(descriptionTextBlock, 1);
                mainGrid.Children.Add(descriptionTextBlock);
            }
            catch (Exception ex)
            {
                var errorTextBlock = new TextBlock
                {
                    Text = $"Error reading file information: {ex.Message}",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 10, 0, 0),
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Foreground = Brushes.Orange
                };
                Grid.SetRow(errorTextBlock, 1);
                mainGrid.Children.Add(errorTextBlock);
            }
        }
        else
        {
            // Display directory information - using StackPanel to wrap multiple TextBlocks
            var contentPanel = new StackPanel
            {
                Margin = new Thickness(0, 10, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };

            contentPanel.Children.Add(new TextBlock
            {
                Text = "This is a directory containing multiple map tracking missions.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 15)
            });

            // Add sub-item information
            if (node.Children.Count > 0)
            {
                contentPanel.Children.Add(new TextBlock
                {
                    Text = $"Contains {node.Children.Count} children",
                    Margin = new Thickness(0, 0, 0, 5)
                });
            }

            Grid.SetRow(contentPanel, 1);
            mainGrid.Children.Add(contentPanel);
        }

        return border;
    }
}
