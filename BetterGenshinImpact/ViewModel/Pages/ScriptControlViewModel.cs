using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.LogParse;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.View.Pages.View;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.View.Windows.Editable;
using BetterGenshinImpact.ViewModel.Pages.View;
using BetterGenshinImpact.ViewModel.Windows.Editable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Violeta.Controls;
using Button = Wpf.Ui.Controls.Button;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;
using StackPanel = Wpf.Ui.Controls.StackPanel;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class ScriptControlViewModel : ViewModel
{
    private readonly ISnackbarService _snackbarService;

    private readonly ILogger<ScriptControlViewModel> _logger = App.GetLogger<ScriptControlViewModel>();

    private readonly IScriptService _scriptService;

    /// <summary>
    /// Configuration group configuration
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<ScriptGroup> _scriptGroups = [];

    /// <summary>
    /// Currently selected configuration group
    /// </summary>
    [ObservableProperty]
    private ScriptGroup? _selectedScriptGroup = null;

    public readonly string ScriptGroupPath = Global.Absolute(@"User\ScriptGroup");
    public readonly string LogPath = Global.Absolute(@"log");


    public override void OnNavigatedTo()
    {
        ReadScriptGroup();
    }

    /// <summary>
    /// Configuration root (DI injection), instance method usage
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Configuration root used when static methods do not have a creator that can pass configuration (see task-context-removal.md section 5)
    /// </summary>
    private static AllConfig RootConfig => BetterGenshinImpact.Service.ConfigService.Config!;

    public ScriptControlViewModel(ISnackbarService snackbarService, IScriptService scriptService, AllConfig config)
    {
        _snackbarService = snackbarService;
        _scriptService = scriptService;
        _config = config;
        ScriptGroups.CollectionChanged += ScriptGroupsCollectionChanged;
    }

    [RelayCommand]
    private void OnAddScriptGroup()
    {
        // Create a TextBox and set autofocus
        var textBox = new System.Windows.Controls.TextBox()
        {
            VerticalAlignment = VerticalAlignment.Top
        };
        textBox.Loaded += (sender, e) =>
        {
            textBox.Focus();
            textBox.SelectAll();
        };
        var str = PromptDialog.Prompt("Please enter the configuration group name", "New Config Group", textBox);
        if (!string.IsNullOrEmpty(str))
        {
            // Check if it already exists
            if (ScriptGroups.Any(x => x.Name == str))
            {
                _snackbarService.Show(
                    "Configuration group already exists",
                    $"Configuration group {str} already exists, please do not add it again.",
                    ControlAppearance.Caution,
                    null,
                    TimeSpan.FromSeconds(2)
                );
            }
            else
            {
                ScriptGroups.Add(new ScriptGroup { Name = str });
            }
        }
    }

    [RelayCommand]
    private void ClearTasks()
    {
        // confirm?
        var result = ThemedMessageBox.Question("Clear all tasks?", "Clear tasks", MessageBoxButton.YesNo, System.Windows.MessageBoxResult.No);
        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        if (SelectedScriptGroup == null)
        {
            return;
        }

        SelectedScriptGroup.Projects.Clear();
        WriteScriptGroup(SelectedScriptGroup);
    }

    [RelayCommand]
    private async Task OpenLogParse()
    {
        if (SelectedScriptGroup == null)
        {
            return;
        }

        GameInfo? gameInfo = null;
        var config = LogParse.LoadConfig();

        OtherConfig.Miyoushe mcfg = _config.OtherConfig.MiyousheConfig;
        if (mcfg.LogSyncCookie && !string.IsNullOrEmpty(mcfg.Cookie))
        {
            config.Cookie = mcfg.Cookie;
        }

        if (!string.IsNullOrEmpty(config.Cookie))
        {
            config.CookieDictionary.TryGetValue(config.Cookie, out gameInfo);
        }



        LogParseConfig.ScriptGroupLogParseConfig? sgpc;
        if (!config.ScriptGroupLogDictionary.TryGetValue(SelectedScriptGroup.Name, out sgpc))
        {
            sgpc = new LogParseConfig.ScriptGroupLogParseConfig();
        }


        // Create StackPanel
        var stackPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(10)
        };

        // Create ComboBox
        var rangeComboBox = new ComboBox
        {
            Width = 200,
            Margin = new Thickness(0, 0, 0, 10),
            VerticalAlignment = VerticalAlignment.Center
        };
        var rangeComboBoxItems = new List<object>
        {
            new { Text = "Current configuration group", Value = "CurrentConfig" },
            new { Text = "all", Value = "All" }
        };
        rangeComboBox.DisplayMemberPath = "Text"; // displayed text
        rangeComboBox.SelectedValuePath = "Value"; // bound value
        rangeComboBox.ItemsSource = rangeComboBoxItems;
        rangeComboBox.SelectedIndex = 0; // The first item is selected by default
        stackPanel.Children.Add(rangeComboBox);


        var dayRangeComboBox = new ComboBox
        {
            Width = 200,
            Margin = new Thickness(0, 0, 0, 10),
            VerticalAlignment = VerticalAlignment.Center
        };
        // Define scope option data
        var dayRangeComboBoxItems = new List<object>
        {
            new { Text = "1 day" , Value = "1" },
            new { Text = "3 days", Value = "3" },
            new { Text = "7 days", Value = "7" },
            new { Text = "15 days", Value = "15" },
            new { Text = "31 days", Value = "31" },
            new { Text = "61 days", Value = "61" },
            new { Text = "92 days", Value = "92" },
            new { Text = "all", Value = "All" }
        };
        dayRangeComboBox.ItemsSource = dayRangeComboBoxItems;
        dayRangeComboBox.DisplayMemberPath = "Text"; // displayed text
        dayRangeComboBox.SelectedValuePath = "Value"; // bound value
        dayRangeComboBox.SelectedIndex = 0;
        stackPanel.Children.Add(dayRangeComboBox);

        CheckBox mergerStatsSwitch = new CheckBox
        {
            Content = "Merge adjacent configuration groups with the same name",
            VerticalAlignment = VerticalAlignment.Center
        };
        stackPanel.Children.Add(mergerStatsSwitch);

        // Switch control: ToggleButton or CheckBox
        CheckBox faultStatsSwitch = new CheckBox
        {
            Content = "Exception statistics",
            VerticalAlignment = VerticalAlignment.Center
        };
        stackPanel.Children.Add(faultStatsSwitch);

        // Switch control: ToggleButton or CheckBox
        CheckBox hoeingStatsSwitch = new CheckBox
        {
            Content = "Count the number of monsters in Hoedemora",
            VerticalAlignment = VerticalAlignment.Center
        };

        //firstRow.Children.Add(toggleSwitch);

        // Add the first line to the StackPanel
        stackPanel.Children.Add(hoeingStatsSwitch);

        // Second row: text box and "?" button
        StackPanel secondRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 10)
        };

        // text box
        TextBox cookieTextBox = new TextBox
        {
            Width = 200,
            Margin = new Thickness(0, 0, 10, 0)
        };
        secondRow.Children.Add(cookieTextBox);

        // "?" button
        Button questionButton = new Button
        {
            Content = "?",
            Width = 30,
            Height = 30
        };

        secondRow.Children.Add(questionButton);

        StackPanel threeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 10)
        };

        // Create a TextBlock
        TextBlock hoeingDelayBlock = new TextBlock
        {
            Text = "Hoeing delay (seconds):",
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 16,
            Margin = new Thickness(0, 0, 10, 0)
        };


        TextBox hoeingDelayTextBox = new TextBox
        {
            Width = 100,
            FontSize = 16,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        threeRow.Children.Add(hoeingDelayBlock);
        threeRow.Children.Add(hoeingDelayTextBox);


        // Add the second line to the StackPanel
        stackPanel.Children.Add(secondRow);
        stackPanel.Children.Add(threeRow);
        //PrimaryButtonText
        var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Log Analysis",
            Content = stackPanel,
            CloseButtonText = "Cancel",
            PrimaryButtonText = "OK",
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        uiMessageBox.SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(uiMessageBox);
        WindowHelper.CenterOnVisibleOwner(uiMessageBox);

        void OnQuestionButtonOnClick(object sender, RoutedEventArgs args)
        {
            WebpageWindow cookieWin = new()
            {
                Title = "Log Analysis",
                Width = 800,
                Height = 600,
                Owner = uiMessageBox,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            cookieWin.NavigateToHtml(TravelsDiaryDetailManager.generHtmlMessage());
            cookieWin.Show();
        }

        questionButton.Click += OnQuestionButtonOnClick;

        //Object assignment
        rangeComboBox.SelectedValue = sgpc.RangeValue;
        dayRangeComboBox.SelectedValue = sgpc.DayRangeValue;
        cookieTextBox.Text = config.Cookie;
        hoeingStatsSwitch.IsChecked = sgpc.HoeingStatsSwitch;
        faultStatsSwitch.IsChecked = sgpc.FaultStatsSwitch;
        mergerStatsSwitch.IsChecked = sgpc.MergerStatsSwitch;

        hoeingDelayTextBox.Text = sgpc.HoeingDelay;

        MessageBoxResult result = await uiMessageBox.ShowDialogAsync();


        if (result == MessageBoxResult.Primary)
        {
            string rangeValue = ((dynamic)rangeComboBox.SelectedItem).Value;
            string dayRangeValue = ((dynamic)dayRangeComboBox.SelectedItem).Value;
            string cookieValue = cookieTextBox.Text;

            //Save configuration file
            sgpc.DayRangeValue = dayRangeValue;
            sgpc.RangeValue = rangeValue;
            sgpc.HoeingStatsSwitch = hoeingStatsSwitch.IsChecked ?? false;
            sgpc.FaultStatsSwitch = faultStatsSwitch.IsChecked ?? false;
            sgpc.MergerStatsSwitch = mergerStatsSwitch.IsChecked ?? false;
            sgpc.HoeingDelay = hoeingDelayTextBox.Text;

            config.Cookie = cookieValue;
            config.ScriptGroupLogDictionary[SelectedScriptGroup.Name] = sgpc;

            if (mcfg.LogSyncCookie && !string.IsNullOrEmpty(cookieValue))
            {
                mcfg.Cookie = cookieValue;
            }

            LogParse.WriteConfigFile(config);


            WebpageWindow win = new()
            {
                Title = "Log Analysis",
                Width = 800,
                Height = 600,
                Owner = Application.Current.MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            void OnHtmlGenerationStatusChanged(string status)
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Toast.Information(status, time: 5000);
                });
            }

            LogParse.HtmlGenerationStatusChanged += OnHtmlGenerationStatusChanged;
            Toast.Information("Preparing data...");
            List<(string FileName, string Date)> fs = LogParse.GetLogFiles(LogPath);
            if (dayRangeValue != "All")
            {
                int n = int.Parse(dayRangeValue);
                if (n < fs.Count)
                {
                    fs = fs.GetRange(fs.Count - n, n);
                }
            }


            //Finalize whether to turn on the hoe switch
            bool hoeingStats = false;

            if ((hoeingStatsSwitch.IsChecked ?? false) && string.IsNullOrEmpty(cookieValue))
            {
                Toast.Warning("If the cookie is not filled in, statistics will not be enabled this time!");
            }

            //Really stored gameinfo
            GameInfo? realGameInfo = gameInfo;
            //The statistics hoe switch is turned on, and the cookie is not empty.
            if ((hoeingStatsSwitch.IsChecked ?? false) && !string.IsNullOrEmpty(cookieValue))
            {
                try
                {
                    Toast.Information("Retrieving travel notes data from Miyoushe, please wait patiently!");
                    gameInfo = await TravelsDiaryDetailManager.UpdateTravelsDiaryDetailManager(cookieValue);
                    Toast.Success($"Miyoushe data has been successfully obtained and analysis has begun. Please wait patiently!");
                }
                catch (Exception e)
                {
                    _logger.LogWarning(e, "Log analysis failed to obtain Miyoushe data: {Msg}", e.Message);
                    if (realGameInfo != null)
                    {
                        Toast.Warning($"Failed to access Miyoushe: {e.Message}, the latest data will not be updated for this time.");
                    }
                    else
                    {
                        Toast.Warning($"Failed to access Miyoushe: {e.Message}, hoeing statistics will not be enabled this time");
                    }
                }
            }

            if (gameInfo != null)
            {
                realGameInfo = gameInfo;

                config.CookieDictionary[cookieValue] = realGameInfo;
                LogParse.WriteConfigFile(config);
            }

            if ((hoeingStatsSwitch.IsChecked ?? false) && realGameInfo != null)
            {
                hoeingStats = true;
            }

            var configGroupEntities = LogParse.ParseFile(fs);
            if (rangeValue == "CurrentConfig")
            {
                //Toast.Success(_selectedScriptGroup.Name);
                configGroupEntities = configGroupEntities.Where(item => SelectedScriptGroup.Name == item.Name).ToList();
            }

            if (configGroupEntities.Count == 0)
            {
                Toast.Warning("Log record not parsed!");
                LogParse.HtmlGenerationStatusChanged -= OnHtmlGenerationStatusChanged;
            }
            else
            {
                configGroupEntities.Reverse();
                try
                {
                    // Generate HTML and load it
                    win.NavigateToHtml(LogParse.GenerHtmlByConfigGroupEntity(configGroupEntities,
                    hoeingStats ? realGameInfo : null, sgpc));
                    win.ShowDialog();
                    // Unsubscribe from events
                    LogParse.HtmlGenerationStatusChanged -= OnHtmlGenerationStatusChanged;

                }
                catch (Exception ex)
                {
                    LogParse.HtmlGenerationStatusChanged -= OnHtmlGenerationStatusChanged;
                    Toast.Error($"Error while generating log analysis: {ex.Message}");
                }
            }
        }
    }

    static string[] GetJsonFiles(string folderPath)
    {
        // Check if the folder exists
        if (!Directory.Exists(folderPath))
        {
            return new string[0];
        }

        // Get all .json files
        return Directory.GetFiles(folderPath, "*.json", SearchOption.TopDirectoryOnly);
    }

    [RelayCommand]
    public void OnOpenLocalScriptRepo()
    {
        _config.ScriptConfig.ScriptRepoHintDotVisible = false;
        ScriptRepoUpdater.Instance.OpenScriptRepoWindow();
    }

    [RelayCommand]
    private void UpdateTasks()
    {
        List<ScriptGroupProject> projects = new();
        List<ScriptGroupProject> oldProjects = new();
        oldProjects.AddRange(SelectedScriptGroup?.Projects ?? []);
        var oldcount = oldProjects.Count;
        List<string> folderNames = new();
        foreach (var project in oldProjects)
        {
            if (project.Type == "Pathing")
            {
                if (!folderNames.Contains(project.FolderName))
                {
                    folderNames.Add(project.FolderName);
                    //Update from Folder
                    var dirPath = $@"{MapPathingViewModel.PathJsonPath}\{project.FolderName}";
                    foreach (var jsonFile in GetJsonFiles(dirPath))
                    {
                        var fileInfo = new FileInfo(jsonFile);
                        var oldProject = oldProjects.FirstOrDefault(item => item.Name == fileInfo.Name);
                        if (oldProject == null)
                        {
                            projects.Add(ScriptGroupProject.BuildPathingProject(fileInfo.Name, project.FolderName));
                        }
                        else
                        {
                            projects.Add(oldProject);
                        }
                    }
                }
            }
            else
            {
                projects.Add(project);
            }
        }

        SelectedScriptGroup?.Projects.Clear();
        foreach (var scriptGroupProject in projects)
        {
            SelectedScriptGroup?.AddProject(scriptGroupProject);
        }

        Toast.Success($"Added {projects.Count - oldcount}map tracking missions");
        if (SelectedScriptGroup != null) WriteScriptGroup(SelectedScriptGroup);
    }

    [RelayCommand]
    private void ReverseTaskOrder()
    {
        List<ScriptGroupProject> projects = new();
        projects.AddRange(SelectedScriptGroup?.Projects.Reverse() ?? []);
        SelectedScriptGroup?.Projects.Clear();
        projects.ForEach(item => SelectedScriptGroup?.Projects.Add(item));
        if (SelectedScriptGroup != null) WriteScriptGroup(SelectedScriptGroup);
    }
    [RelayCommand]
    public void AddScriptGroupNextFlag(ScriptGroup? item)
    {
        foreach (var scriptGroup in ScriptGroups)
        {
            scriptGroup.NextFlag = false;
        }

        if (item != null)
        {
            item.NextFlag = true;
            _config.NextScriptGroupName = item.Name;
        }
    }

    [RelayCommand]
    public void OnCopyScriptGroup(ScriptGroup? item)
    {
        if (item == null)
        {
            return;
        }

        var textBox = new System.Windows.Controls.TextBox()
        {
            VerticalAlignment = VerticalAlignment.Top
        };
        textBox.Loaded += (sender, e) =>
        {
            textBox.Focus();
            textBox.SelectAll();
        };

        var str = PromptDialog.Prompt("Please enter the configuration group name", "Copy configuration group", textBox, item.Name);
        if (!string.IsNullOrEmpty(str))
        {
            // Check if it already exists
            if (ScriptGroups.Any(x => x.Name == str))
            {
                _snackbarService.Show(
                    "Configuration group already exists",
                    $"Configuration group {str} already exists, replication failed",
                    ControlAppearance.Caution,
                    null,
                    TimeSpan.FromSeconds(2)
                );
            }
            else
            {
                var newScriptGroup = ScriptGroup.FromJson(JsonSerializer.Serialize(item));
                newScriptGroup.Name = str;
                ScriptGroups.Add(newScriptGroup);
            }
        }
    }

    [RelayCommand]
    public void OnRenameScriptGroup(ScriptGroup? item)
    {
        if (item == null)
        {
            return;
        }

        var textBox = new System.Windows.Controls.TextBox()
        {
            VerticalAlignment = VerticalAlignment.Top
        };
        textBox.Loaded += (sender, e) =>
        {
            textBox.Focus();
            textBox.SelectAll();
        };

        var str = PromptDialog.Prompt("Please enter the configuration group name", "Rename configuration group", textBox, item.Name);
        if (!string.IsNullOrEmpty(str))
        {
            if (item.Name == str)
            {
                return;
            }

            // Check if it already exists
            if (ScriptGroups.Any(x => x.Name == str))
            {
                _snackbarService.Show(
                    "Configuration group already exists",
                    $"Configuration group {str} already exists, renaming failed",
                    ControlAppearance.Caution,
                    null,
                    TimeSpan.FromSeconds(2)
                );
            }
            else
            {
                File.Move(Path.Combine(ScriptGroupPath, $"{item.Name}.json"), Path.Combine(ScriptGroupPath, $"{str}.json"));
                item.Name = str;
                if (item.NextFlag)
                {
                    _config.NextScriptGroupName = item.Name;
                }
                WriteScriptGroup(item);
            }
        }
    }

    [RelayCommand]
    public void OnDeleteScriptGroup(ScriptGroup? item)
    {
        if (item == null)
        {
            return;
        }

        try
        {
            ScriptGroups.Remove(item);
            File.Delete(Path.Combine(ScriptGroupPath, $"{item.Name}.json"));
            _snackbarService.Show(
                "Configuration group deleted successfully",
                $"Configuration group {item.Name} has been deleted",
                ControlAppearance.Success,
                null,
                TimeSpan.FromSeconds(2)
            );
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed when deleting configuration group configuration");
            _snackbarService.Show(
                "Failed to delete configuration group configuration",
                $"Deletion of configuration group {item.Name} failed!",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(3)
            );
        }
    }

    [RelayCommand]
    private void OnAddJsScript()
    {
        var list = LoadAllJsScriptProjects();
        var stackPanel = CreateJsScriptSelectionPanel(list, typeof(CheckBox));

        var result = PromptDialog.Prompt("Please select the JS script you need to add", "Please select the JS script you need to add", stackPanel, new Size(500, 600));
        if (!string.IsNullOrEmpty(result))
        {
            AddSelectedJsScripts((StackPanel)stackPanel.Content);
        }
    }

    internal static ScrollViewer CreateJsScriptSelectionPanel(List<ScriptProject> list, Type selectType)
    {
        var stackPanel = new StackPanel();

        var filterTextBox = new TextBox
        {
            Margin = new Thickness(0, 0, 0, 10),
            PlaceholderText = "Enter search criteria...",
        };
        filterTextBox.TextChanged += delegate { ApplyJsScriptFilter(stackPanel, list, filterTextBox.Text, selectType); };
        stackPanel.Children.Add(filterTextBox);

        AddJsScriptsToPanel(stackPanel, list, filterTextBox.Text, selectType);

        var scrollViewer = new ScrollViewer
        {
            Content = stackPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            //Height = 435 // fixed height
        };

        return scrollViewer;
    }

    private static void ApplyJsScriptFilter(StackPanel parentPanel, List<ScriptProject> scripts, string filter, Type selectType)
    {
        if (parentPanel.Children.Count > 0)
        {
            List<UIElement> removeElements = new List<UIElement>();
            foreach (UIElement parentPanelChild in parentPanel.Children)
            {
                if (parentPanelChild is FrameworkElement frameworkElement && frameworkElement.Name.StartsWith("dynamic_"))
                {
                    removeElements.Add(frameworkElement);
                }
            }

            removeElements.ForEach(parentPanel.Children.Remove);
        }

        AddJsScriptsToPanel(parentPanel, scripts, filter, selectType);
    }

    private static void AddJsScriptsToPanel(StackPanel parentPanel, List<ScriptProject> scripts, string filter, Type selectType)
    {
        foreach (var script in scripts)
        {
            var displayText = script.FolderName + " - " + script.Manifest.Name;

            if (!string.IsNullOrEmpty(filter) &&
                !displayText.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !script.FolderName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !script.Manifest.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (selectType == typeof(CheckBox))
            {
                var checkBox = new CheckBox
                {
                    Content = displayText,
                    Tag = script.FolderName,
                    Margin = new Thickness(0, 2, 0, 2),
                    Name = "dynamic_" + Guid.NewGuid().ToString().Replace("-", "_")
                };
                parentPanel.Children.Add(checkBox);
            }
            else if (selectType == typeof(RadioButton))
            {
                var radioButton = new RadioButton
                {
                    Content = displayText,
                    Tag = script.FolderName,
                    Margin = new Thickness(0, 2, 0, 2),
                    Name = "dynamic_" + Guid.NewGuid().ToString().Replace("-", "_"),
                    GroupName = "JsScriptsRadioButtonGroup"
                };
                parentPanel.Children.Add(radioButton);
            }
            else
            {
                throw new ArgumentOutOfRangeException();
            }
        }
    }

    private void AddSelectedJsScripts(StackPanel stackPanel)
    {
        foreach (var child in stackPanel.Children)
        {
            if (child is CheckBox { IsChecked: true } checkBox && checkBox.Tag is string folderName)
            {
                SelectedScriptGroup?.AddProject(new ScriptGroupProject(new ScriptProject(folderName)));
            }
        }
    }

    [RelayCommand]
    private void OnAddKmScript()
    {
        var list = LoadAllKmScripts();
        var combobox = new ComboBox
        {
            VerticalAlignment = VerticalAlignment.Top
        };

        foreach (var fileInfo in list)
        {
            combobox.Items.Add(fileInfo.Name);
        }

        var str = PromptDialog.Prompt("Please select the keyboard and mouse script you need to add", "Please select the keyboard and mouse script you need to add", combobox);
        if (!string.IsNullOrEmpty(str))
        {
            SelectedScriptGroup?.AddProject(ScriptGroupProject.BuildKeyMouseProject(str));
        }
    }

    [RelayCommand]
    private void OnAddShell()
    {
        var str = PromptDialog.Prompt("Performing shell operations is extremely risky! Please do not enter instructions you do not understand! To avoid causing safety hazards and damaging the system! \nThe game may lose focus when executing the shell", "Please enter the shell that needs to be executed");
        if (!string.IsNullOrEmpty(str))
        {
            SelectedScriptGroup?.AddProject(ScriptGroupProject.BuildShellProject(str));
        }
    }

    [RelayCommand]
    private async Task OnAddPathing()
    {
        try
        {
            // Load data in background thread
            var root = await Task.Run(() => FileTreeNodeHelper.LoadDirectory<PathingTask>(MapPathingViewModel.PathJsonPath));

            // Create a selection panel asynchronously
            var stackPanel = await CreatePathingScriptSelectionPanelAsync(root.Children);

            // Show selection dialog
            var result = PromptDialog.Prompt(
                "Please select the map tracking task you want to add",
                "Please select the map tracking task you want to add",
                stackPanel,
                new Size(600, 720));

            if (!string.IsNullOrEmpty(result))
            {
                AddSelectedPathingScripts((StackPanel)stackPanel.Content);
            }
        }
        catch (Exception ex)
        {
            Toast.Error($"Failed to load map tracking mission: {ex.Message}");
            _logger.LogError(ex, "An error occurred while loading the map tracking mission");
        }
    }

    // Add anti-shake timer field
    private DispatcherTimer? _debounceTimer;
    private const int DebounceDelayMs = 300;

    // Mapping of storage paths and UI elements
    private readonly Dictionary<string, FrameworkElement> _nodeUIElements = [];

    /// <summary>
    /// Asynchronously create map tracking task selection panel
    /// </summary>
    private async Task<ScrollViewer> CreatePathingScriptSelectionPanelAsync(IEnumerable<FileTreeNode<PathingTask>> list)
    {
        var stackPanel = new StackPanel();
        CheckBox excludeCheckBox = new()
        {
            Content = "Exclude selected directories",
            VerticalAlignment = VerticalAlignment.Center,
        };
        CheckBox deepCheckBox = new()
        {
            Content = "Deep search",
            VerticalAlignment = VerticalAlignment.Center,
        };
        TextBox filterTextBox = new()
        {
            Margin = new Thickness(0, 0, 0, 10),
            PlaceholderText = "Enter filter criteria...",
        };

        // Initialize anti-shake timer
        _debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(DebounceDelayMs)
        };

        excludeCheckBox.Click += delegate
        {
            _ = ApplyFilterToExistingNodesAsync(list, filterTextBox.Text, excludeCheckBox.IsChecked, deepCheckBox.IsChecked);
        };
        deepCheckBox.Click += delegate
        {
            _ = ApplyFilterToExistingNodesAsync(list, filterTextBox.Text, excludeCheckBox.IsChecked, deepCheckBox.IsChecked);
        };
        filterTextBox.TextChanged += delegate
        {
            _debounceTimer.Stop();

            // Set timer callback
            _debounceTimer.Tick -= OnDebounceTimerTick;
            _debounceTimer.Tick += OnDebounceTimerTick;

            _debounceTimer.Start();
            void OnDebounceTimerTick(object? sender, EventArgs e)
            {
                _debounceTimer.Stop();
                _debounceTimer.Tick -= OnDebounceTimerTick;
                _ = ApplyFilterToExistingNodesAsync(list, filterTextBox.Text, excludeCheckBox.IsChecked, deepCheckBox.IsChecked);
            }
        };

        stackPanel.Children.Add(excludeCheckBox);
        stackPanel.Children.Add(deepCheckBox);
        stackPanel.Children.Add(filterTextBox);

        // Build UI tree asynchronously
        await BuildCompleteUITreeAsync(stackPanel, list, 0);

        filterTextBox.Focus();

        var scrollViewer = new ScrollViewer
        {
            Content = stackPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        return scrollViewer;
    }

    /// <summary>
    /// Build a complete UI tree asynchronously
    /// </summary>
    /// <param name="parentPanel">Build the content’s parent container</param>
    /// <param name="nodes">The set of nodes to be built</param>
    /// <param name="depth">Depth of build</param>
    private async Task BuildCompleteUITreeAsync(StackPanel parentPanel, IEnumerable<FileTreeNode<PathingTask>>? nodes, int depth)
    {
        if (nodes == null)
            return;

        var nodeList = nodes.ToList();

        for (int i = 0; i < nodeList.Count; i += 1)
        {
            var batch = nodeList.Skip(i).Take(1);

            // Create UI elements in the UI thread and add them to the panel
            await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                foreach (var node in batch)
                {
                    var element = CreateUIElementForNode(node, depth);
                    parentPanel.Children.Add(element);

                    // If it is a directory and has child nodes, build the child nodes recursively
                    if (node.IsDirectory && node.Children?.Any() == true && element is Expander expander)
                    {
                        if (expander.Content is StackPanel childPanel)
                        {
                            await BuildCompleteUITreeAsync(childPanel, node.Children, depth + 1);
                        }
                    }
                }
            }, DispatcherPriority.Background);

            // Give up control and avoid blocking the UI thread for a long time
            await Task.Delay(1);
        }
    }
    
    /// <summary>
    /// Create UI elements for individual nodes
    /// </summary>
    /// <param name="node">File tree node</param>
    /// <param name="depth">Node depth</param>
    /// UI element created by <returns></returns>
    private FrameworkElement CreateUIElementForNode(FileTreeNode<PathingTask> node, int depth)
    {
        var checkBox = new CheckBox
        {
            Content = node.FileName,
            Tag = node.FilePath,
            Margin = new Thickness(depth * 30, 0, 0, 0),
            Name = "dynamic_" + Guid.NewGuid().ToString().Replace("-", "_")
        };

        // Mapping of storage paths and UI elements
        if (!string.IsNullOrEmpty(node.FilePath))
            _nodeUIElements[node.FilePath] = checkBox;

        if (node.IsDirectory)
        {
            // If the parent node does not have any child content, it cannot be checked.
            if (node.Children == null || node.Children.Count == 0)
                checkBox.IsEnabled = false;

            var childPanel = new StackPanel();
            checkBox.IsThreeState = true;
            var expander = new Expander
            {
                Header = checkBox,
                Content = childPanel,
                IsExpanded = false,
                Name = "dynamic_" + Guid.NewGuid().ToString().Replace("-", "_"),
                Visibility = Visibility.Visible
            };

            // Mapping of storage paths and UI elements
            if (!string.IsNullOrEmpty(node.FilePath))
            {
                _nodeUIElements[node.FilePath + "_expander"] = expander;
            }

            // Modify event handling: only switch between selecting all and unselecting all when the user clicks
            checkBox.Click += (s, e) => HandleDirectoryCheckBoxClick(checkBox, childPanel);

            return expander;
        }
        else
        {
            // Add a state change event to the file checkbox to update the parent state
            checkBox.Checked += (s, e) => UpdateParentCheckBoxState(checkBox);
            checkBox.Unchecked += (s, e) => UpdateParentCheckBoxState(checkBox);

            return checkBox;
        }
    }

    /// <summary>
    /// Asynchronously apply filters to existing nodes
    /// <param name="nodes">Node set to be filtered</param>
    /// <param name="filter">Filter keywords entered by the user</param>
    /// <param name="excludeSelectedFolder">Exclude selected directories</param>
    /// <param name="isDeepSearch">Depth search function</param>
    /// </summary>
    private async Task ApplyFilterToExistingNodesAsync(IEnumerable<FileTreeNode<PathingTask>> nodes, string filter, bool? excludeSelectedFolder = false, bool? isDeepSearch = false)
    {
        var filteredResult = await Task.Run(() =>
        {
            IEnumerable<FileTreeNode<PathingTask>> filteredNodes = nodes;

            // If excluding selected directories is enabled, these directories will be filtered out first.
            if (excludeSelectedFolder ?? false)
            {
                List<string> skipFolderNames = SelectedScriptGroup?.Projects.ToList().Select(item => item.FolderName).Distinct().ToList() ?? [];
                string jsonString = JsonSerializer.Serialize(nodes);
                var copiedNodes = JsonSerializer.Deserialize<ObservableCollection<FileTreeNode<PathingTask>>>(jsonString);
                if (copiedNodes != null)
                {
                    copiedNodes = FileTreeNodeHelper.FilterTree(copiedNodes, skipFolderNames);
                    copiedNodes = FileTreeNodeHelper.FilterEmptyNodes(copiedNodes);
                    filteredNodes = copiedNodes;
                }
            }

            return filteredNodes;
        });

        // Update visibility in UI thread
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            // Reset visibility of all nodes
            foreach (var element in _nodeUIElements.Values)
                element.Visibility = Visibility.Collapsed;

            UpdateNodesVisibility(filteredResult, filter, isDeepSearch);
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Update node visibility and expanded status
    /// </summary>
    /// <param name="nodes">The set of file tree nodes to be processed</param>
    /// <param name="filter">Filter keywords entered by the user</param>
    /// <param name="isDeepSearch">Whether to enable deep search</param>
    /// <param name="depth">The depth level of the current node in the tree</param>
    /// <param name="parentMatched">Whether the parent of the current node already matches the filter condition</param>
    /// <param name="returnMatchStatus"> Whether to return matching status (for child node processing) </param>
    /// <returns>returnMatchStatus returns whether it contains matching nodes </returns>
    private bool UpdateNodesVisibility(IEnumerable<FileTreeNode<PathingTask>> nodes, string filter, bool? isDeepSearch, int depth = 0, bool parentMatched = false, bool returnMatchStatus = false)
    {
        bool containsMatch = false;

        foreach (var node in nodes)
        {
            if (string.IsNullOrEmpty(node.FilePath))
                continue;

            bool nodeMatches = !string.IsNullOrEmpty(filter) && IsNodeMatched(node, filter);
            bool shouldShow = ShouldShowNode(node, filter, isDeepSearch, depth, parentMatched);

            // Update node visibility
            if (_nodeUIElements.TryGetValue(node.FilePath, out var element))
            {
                element.Visibility = shouldShow ? Visibility.Visible : Visibility.Collapsed;
                if (shouldShow && nodeMatches && returnMatchStatus)
                    containsMatch = true;
            }

            // If it is a directory node, recursively process the child nodes and update the expansion status
            if (node.IsDirectory && _nodeUIElements.TryGetValue(node.FilePath + "_expander", out var expanderElement) && expanderElement is Expander expander)
            {
                if (shouldShow)
                {
                    // Process child nodes recursively and pass in returnMatchStatus = true to obtain the matching status of child nodes.
                    bool childContainsMatch = UpdateNodesVisibility(node.Children, filter, isDeepSearch, depth + 1, nodeMatches || parentMatched, true);

                    // If the child node contains a match and the match status needs to be returned, the current level is also marked as containing a match.
                    if (childContainsMatch && returnMatchStatus)
                        containsMatch = true;

                    expander.IsExpanded = ShouldExpandNode(filter, nodeMatches, parentMatched, childContainsMatch, depth, isDeepSearch, GetParentFolderName(node));
                    expander.Visibility = Visibility.Visible;
                }
                else
                {
                    expander.Visibility = Visibility.Collapsed;
                }
            }
        }

        return containsMatch;
    }

    /// <summary>
    /// Whether this node should be displayed
    /// </summary>
    /// <param name="node">Node to be checked</param>
    /// <param name="filter">Filter criteria</param>
    /// <param name="isDeepSearch">Whether to enable deep search</param>
    /// <param name="currentDepth">Current depth</param>
    /// Whether the parent node of <param name="parentMatched"> has matched </param>
    /// <returns> Whether the node </returns> should be displayed
    private static bool ShouldShowNode(FileTreeNode<PathingTask> node, string filter, bool? isDeepSearch = false, int currentDepth = 0, bool parentMatched = false)
    {
        // If there are no filter conditions, display all nodes
        if (string.IsNullOrEmpty(filter))
            return true;

        // If the parent node of the node is matched at any level, all its child contents will be displayed regardless of the depth limit.
        if (parentMatched)
            return true;

        bool currentNodeMatches = IsNodeMatched(node, filter);

        // If the node matches, display the node
        if (currentNodeMatches)
            return true;

        // Under the premise of not exceeding the allowed depth, recurse the directory node and determine whether all its child nodes should be displayed one by one.
        if (currentDepth >= GetMaxDepth(isDeepSearch, GetParentFolderName(node)))
            return false;

        if (node.IsDirectory && node.Children?.Any() == true)
        {
            foreach (var child in node.Children)
            {
                // When recursing, pass the matching status of the current node. If any node at the current depth should be displayed, the current node should also be displayed.
                if (ShouldShowNode(child, filter, isDeepSearch, currentDepth + 1, currentNodeMatches))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Does the node match
    /// </summary>
    /// <param name="node">Node to be checked</param>
    /// <param name="filter">Filter criteria</param>
    /// Does <returns> match </returns>
    private static bool IsNodeMatched(FileTreeNode<PathingTask> node, string filter)
    {
        // Does the node name match
        if (node.FileName?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
            return true;

        // Looking back, whether there is at least a matching segment in the node path
        if (!string.IsNullOrEmpty(node.FilePath))
        {
            var relativePath = Path.GetRelativePath(MapPathingViewModel.PathJsonPath, node.FilePath);
            var pathSegments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // Process path segment matching, and the extension needs to be removed from the file name
            foreach (var segment in pathSegments)
            {
                // If this is the last segment and is not a directory, then match after removing the extension
                var segmentToMatch = segment;
                if (segment == pathSegments.Last() && !node.IsDirectory)
                {
                    segmentToMatch = Path.GetFileNameWithoutExtension(segment);
                }

                if (segmentToMatch.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the node should automatically expand
    /// </summary>
    /// <param name="filter">Filter criteria</param>
    /// <param name="currentNodeMatches"> Whether the current node matches </param>
    /// Whether the parent node of <param name="parentMatched"> has matched </param>
    /// Does the <param name="childContainsMatch"> subtree contain matching </param>
    /// <param name="depth">Current depth</param>
    /// <param name="isDeepSearch">Whether to enable deep search</param>
    /// <param name="parentFolderName">Parent folder name</param>
    /// Should <returns> expand </returns>
    private static bool ShouldExpandNode(string filter, bool currentNodeMatches, bool parentMatched, bool childContainsMatch, int depth, bool? isDeepSearch, string? parentFolderName)
    {
        // If there are no filter conditions (the input box is empty), all nodes will not be expanded.
        if (string.IsNullOrEmpty(filter))
            return false;

        // If the parent node of the node has been matched, the subdirectory will no longer be expanded to facilitate browsing.
        if (parentMatched)
            return false;

        // When the depth of the node is greater than or equal to the depth limit, it will no longer be expanded.
        if (depth >= GetMaxDepth(isDeepSearch, parentFolderName))
            return false;

        // The node name directly matches and is automatically expanded.
        if (!string.IsNullOrEmpty(filter) && currentNodeMatches)
            return true;

        // At least one matching node exists in the node's subtree. Automatically expand the node to display deep matching nodes.
        if (childContainsMatch)
            return true;

        return false;
    }

    /// <summary>
    /// Get the parent folder name of the node
    /// </summary>
    /// <param name="node">Node</param>
    /// <returns>Parent folder name</returns>
    private static string? GetParentFolderName(FileTreeNode<PathingTask> node)
    {
        // If the node has no file path, returns null
        if (string.IsNullOrEmpty(node.FilePath))
            return null;

        // Get the path relative to PathJsonPath
        var relativePath = Path.GetRelativePath(MapPathingViewModel.PathJsonPath, node.FilePath);
        var pathSegments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Return the first-level directory name
        return pathSegments.Length > 0 ? pathSegments[0] : null;
    }

    /// <summary>
    /// Get the maximum depth allowed
    /// </summary>
    /// <param name="isDeepSearch">Whether to enable deep search</param>
    /// <param name="parentFolderName">Parent folder file name content</param>
    /// <param name="currentNodeMatched"> Whether the current node matches </param>
    /// Whether the parent node of <param name="parentMatched"> has matched </param>
    /// <returns>Allowed depth</returns>
    private static int GetMaxDepth(bool? isDeepSearch, string? parentFolderName, bool currentNodeMatched = false, bool parentMatched = false)
    {
        // If deep search is enabled, all sub-content is allowed
        if (isDeepSearch == true)
            return int.MaxValue;

        // Allow all child content if current node matches or parent node already matches
        if (currentNodeMatched || parentMatched)
            return int.MaxValue;

        int defaultDepth = 1;

        // Deep expansion of special directories
        if (parentFolderName == "local specialty")
            return defaultDepth + 1;

        return defaultDepth;
    }

    /// <summary>
    /// Handle directory checkbox click event
    /// </summary>
    /// <param name="checkBox">Clicked directory checkbox</param>
    /// <param name="childPanel">Sub-panel</param>
    private void HandleDirectoryCheckBoxClick(CheckBox checkBox, StackPanel childPanel)
    {
        var childCheckBoxes = GetAllChildCheckBoxes(childPanel);

        // Determine the target status: If all sub-items are selected, unselect all; otherwise, select all
        bool allChildrenChecked = childCheckBoxes.Count > 0 && childCheckBoxes.All(cb => cb.IsChecked == true);
        bool targetState = !allChildrenChecked;

        checkBox.IsChecked = targetState;
        SetChildCheckBoxesState(childPanel, targetState);
        UpdateParentCheckBoxState(checkBox);
    }

    /// <summary>
    /// Recursively get all sub-checkboxes in the panel
    /// </summary>
    /// <param name="panel">Acquired panel</param>
    /// <returns>List of all sub-checkboxes</returns>
    private List<CheckBox> GetAllChildCheckBoxes(StackPanel panel)
    {
        var checkBoxes = new List<CheckBox>();

        foreach (var child in panel.Children)
        {
            if (child is CheckBox checkBox)
            {
                checkBoxes.Add(checkBox);
            }
            else if (child is Expander expander)
            {
                if (expander.Header is CheckBox headerCheckBox)
                {
                    checkBoxes.Add(headerCheckBox);
                }

                if (expander.Content is StackPanel nestedPanel)
                {
                    checkBoxes.AddRange(GetAllChildCheckBoxes(nestedPanel));
                }
            }
        }

        return checkBoxes;
    }

    /// <summary>
    /// Update the tri-state state of the parent checkbox
    /// </summary>
    /// <param name="changedCheckBox">Checkbox</param> whose status has changed
    private void UpdateParentCheckBoxState(CheckBox changedCheckBox)
    {
        // Find parent checkbox
        var parentCheckBox = FindParentCheckBox(changedCheckBox);
        if (parentCheckBox == null)
            return;

        // Get all checkboxes at the same level
        var siblingCheckBoxes = GetSiblingCheckBoxes(changedCheckBox);

        // Calculation status
        int checkedCount = siblingCheckBoxes.Count(cb => cb.IsChecked == true);
        int uncheckedCount = siblingCheckBoxes.Count(cb => cb.IsChecked == false);
        int indeterminateCount = siblingCheckBoxes.Count(cb => cb.IsChecked == null);

        // Set parent checkbox state
        if (checkedCount == siblingCheckBoxes.Count)
            parentCheckBox.IsChecked = true;
        else if (uncheckedCount == siblingCheckBoxes.Count)
            parentCheckBox.IsChecked = false;
        else
            parentCheckBox.IsChecked = null;

        // Recursively update the parent
        UpdateParentCheckBoxState(parentCheckBox);
    }

    /// <summary>
    /// Finds the parent checkbox of a specified checkbox
    /// </summary>
    /// <param name="checkBox">Current checkbox</param>
    /// <returns>The parent checkbox, or null if there is none</returns>
    private CheckBox? FindParentCheckBox(CheckBox checkBox)
    {
        var filePath = checkBox.Tag as string;
        if (string.IsNullOrEmpty(filePath))
            return null;

        // Get parent directory path
        var parentPath = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(parentPath))
            return null;

        // Find parent checkbox
        if (_nodeUIElements.TryGetValue(parentPath, out var parentElement) && parentElement is CheckBox parentCheckBox)
        {
            return parentCheckBox;
        }

        return null;
    }

    /// <summary>
    /// Get all checkboxes at the same level
    /// </summary>
    /// <param name="checkBox">Current checkbox</param>
    /// <returns>Sibling checkbox list</returns>
    private static List<CheckBox> GetSiblingCheckBoxes(CheckBox checkBox)
    {
        // First try to get the logical parent
        var parent = LogicalTreeHelper.GetParent(checkBox) as FrameworkElement;

        // If logical parent does not exist, try visual parent
        parent ??= VisualTreeHelper.GetParent(checkBox) as FrameworkElement;

        // If the current element is the Expander's Header, get the Expander's parent
        if (parent is Expander expander)
        {
            parent = LogicalTreeHelper.GetParent(expander) as FrameworkElement ??
                     VisualTreeHelper.GetParent(expander) as FrameworkElement;
        }

        // Traverse sibling elements
        var siblings = new List<CheckBox>();
        if (parent is StackPanel stackPanel)
        {
            foreach (var child in stackPanel.Children)
            {
                if (child is CheckBox siblingCheckBox)
                    siblings.Add(siblingCheckBox);
                else if (child is Expander childExpander && childExpander.Header is CheckBox expanderCheckBox)
                    siblings.Add(expanderCheckBox);
            }
        }

        return siblings;
    }

    /// <summary>
    /// Set child checkbox state recursively
    /// </summary>
    /// <param name="childStackPanel">Sub-panel</param>
    /// <param name="state">Target status</param>
    private static void SetChildCheckBoxesState(StackPanel childStackPanel, bool state)
    {
        foreach (var child in childStackPanel.Children)
        {
            if (child is CheckBox checkBox)
            {
                checkBox.IsChecked = state;
            }
            else if (child is Expander expander && expander.Content is StackPanel nestedStackPanel)
            {
                if (expander.Header is CheckBox headerCheckBox)
                {
                    headerCheckBox.IsChecked = state;
                }

                SetChildCheckBoxesState(nestedStackPanel, state);
            }
        }
    }

    private void AddSelectedPathingScripts(StackPanel stackPanel)
    {
        foreach (var child in stackPanel.Children)
        {
            if (child is CheckBox { IsChecked: true } checkBox && checkBox.Tag is string filePath)
            {
                var fileInfo = new FileInfo(filePath);
                if (!fileInfo.Attributes.HasFlag(FileAttributes.Directory))
                {
                    var relativePath = Path.GetRelativePath(MapPathingViewModel.PathJsonPath, fileInfo.Directory!.FullName);
                    SelectedScriptGroup?.AddProject(ScriptGroupProject.BuildPathingProject(fileInfo.Name, relativePath));
                }
            }
            else if (child is Expander { Content: StackPanel nestedStackPanel })
            {
                AddSelectedPathingScripts(nestedStackPanel);
            }
        }
    }

    // private Dictionary<string, List<FileInfo>> LoadAllPathingScripts()
    // {
    //     var folder = Global.Absolute(@"User\AutoPathing");
    //     var directories = Directory.GetDirectories(folder);
    //     var result = new Dictionary<string, List<FileInfo>>();
    //
    //     foreach (var directory in directories)
    //     {
    //         var dirInfo = new DirectoryInfo(directory);
    //         var files = dirInfo.GetFiles("*.*", SearchOption.TopDirectoryOnly).ToList();
    //         result.Add(dirInfo.Name, files);
    //     }
    //
    //     return result;
    // }

    internal static List<ScriptProject> LoadAllJsScriptProjects()
    {
        var path = Global.ScriptPath();
        Directory.CreateDirectory(path);
        // Get all script items
        var projects = Directory.GetDirectories(path)
            .Select(x =>
            {
                try
                {
                    return new ScriptProject(Path.GetFileName(x));
                }
                catch (Exception e)
                {
                    Toast.Warning($"Failed to load single script: {e.Message}");
                    return null;
                }
            })
            .Where(x => x != null)
            .ToList();
        return projects;
    }

    private List<FileInfo> LoadAllKmScripts()
    {
        var folder = Global.Absolute(@"User\KeyMouseScript");
        Directory.CreateDirectory(folder);
        // Get all script items
        var files = Directory.GetFiles(folder, "*.*",
            SearchOption.AllDirectories);

        return files.Select(file => new FileInfo(file)).ToList();
    }

    [RelayCommand]
    public async Task OnEditScriptCommon(ScriptGroupProject? item)
    {
        if (item == null)
        {
            return;
        }

        await ShowEditWindowAsync(item);

        // foreach (var group in ScriptGroups)
        // {
        //     WriteScriptGroup(group);
        // }
    }

    [RelayCommand]
    private void AddNextFlag(ScriptGroupProject? item)
    {
        if (item == null || SelectedScriptGroup == null)
        {
            return;
        }

        List<ValueTuple<string, int, string, string>> nextScheduledTask = _config.NextScheduledTask;
        var nst = nextScheduledTask.Find(item2 => item2.Item1 == SelectedScriptGroup?.Name);
        if (nst != default)
        {
            nextScheduledTask.Remove(nst);
        }

        nextScheduledTask.Add((SelectedScriptGroup?.Name ?? "", item.Index, item.FolderName, item.Name));
        foreach (var item1 in SelectedScriptGroup?.Projects ?? [])
        {
            item1.NextFlag = false;
        }

        item.NextFlag = true;
    }

    public static async Task ShowEditWindowAsync(ScriptGroupProject project)
    {
        using var viewModel = new ScriptGroupProjectEditorViewModel(project);
        var editor = new ScriptGroupProjectEditor(viewModel);
        var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Modify general settings",
            Content = editor,
            CloseButtonText = "Close",
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        WindowHelper.CenterOnVisibleOwner(uiMessageBox);
        await uiMessageBox.ShowDialogAsync();
        editor.DataContext = null;
    }

    [RelayCommand]
    public void OnEditJsScriptSettings(ScriptGroupProject? item)
    {
        if (item == null)
        {
            return;
        }

        if (item.Project == null)
        {
            item.BuildScriptProjectRelation();
        }

        if (item.Project == null)
        {
            return;
        }

        if (item.Type == "Javascript")
        {
            // When the HTML settings page is declared, it will be opened first; if it cannot be opened, the reason will be prompted. If the script also provides settings_ui, the basic form will be used instead.
            if (!string.IsNullOrWhiteSpace(item.Project.Manifest.SettingsHtml))
            {
                if (OpenJsScriptHtmlSettings(item, item.Project) is not { } reason)
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(item.Project.Manifest.SettingsUi))
                {
                    Toast.Warning("Unable to open script settings page:" + reason);
                    return;
                }

                Toast.Warning($"Unable to open the script settings page: {reason}, the basic settings form has been used instead");
            }

            if (item.JsScriptSettingsObject == null)
            {
                item.JsScriptSettingsObject = new ExpandoObject();
            }

            var ui = item.Project.LoadSettingUi(item.JsScriptSettingsObject);
            if (ui == null)
            {
                Toast.Warning("This script provides no custom configuration");
                return;
            }

            var uiMessageBox = new Wpf.Ui.Controls.MessageBox
            {
                Title = "Modify JS script custom settings",
                Content = ui,
                CloseButtonText = "Close",
                Owner = Application.Current.MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            WindowHelper.CenterOnVisibleOwner(uiMessageBox);
            uiMessageBox.ShowDialogAsync();

            // Due to the existence of JsScriptSettingsObject, the configuration can only be saved manually again here.
            foreach (var group in ScriptGroups)
            {
                WriteScriptGroup(group);
            }
        }
        else
        {
            Toast.Warning("Only JS scripts have custom configurations");
        }
    }

    /// <summary>
    /// Open the HTML settings page implemented by the script author; each time the page is saved, the setting values ​​are immediately replaced and written to the configuration group file to which it belongs.
    /// </summary>
    /// <param name="item">Configure JS scripts in the group. </param>
    /// <param name="project">Script project. </param>
    /// <returns>The reason when it cannot be opened; it is null after it is opened and closed normally. </returns>
    private string? OpenJsScriptHtmlSettings(ScriptGroupProject item, ScriptProject project)
    {
        ScriptSettingsHtmlPage page;
        try
        {
            page = ScriptSettingsHtmlPage.Resolve(project.ProjectPath, project.Manifest);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }

        return JsScriptHtmlSettingsWindow.Show(new ScriptSettingsEditRequest(page, "scheduler", false,
            () => ScriptSettingsJson.FromExpando(item.JsScriptSettingsObject),
            settings =>
            {
                // When writing fails, the exception will be displayed on the page, not just a prompt will pop up.
                var group = item.GroupInfo ?? throw new InvalidOperationException("The configuration group where the script is located cannot be found and cannot be saved.");
                item.JsScriptSettingsObject = ScriptSettingsJson.ToExpando(settings);
                SaveScriptGroupFile(group);
            }), Application.Current.MainWindow);
    }

    [RelayCommand]
    public async void OnDeleteScriptByFolder(ScriptGroupProject? item)
    {
        if (item == null)
        {
            return;
        }

        if (SelectedScriptGroup != null)
        {
            var toBeDeletedProjects = SelectedScriptGroup.Projects
                .Where(item2 => item2.FolderName == item.FolderName)
                .ToList();

            foreach (var project in toBeDeletedProjects)
            {
                SelectedScriptGroup.Projects.Remove(project);
            }

            _snackbarService.Show(
                "Script configuration removed successfully",
                $"All associated configurations under {item.FolderName} have been removed",
                ControlAppearance.Success,
                null,
                TimeSpan.FromSeconds(2)
            );
        }
    }

    [RelayCommand]
    public void OnDeleteScript(ScriptGroupProject? item)
    {
        if (item == null)
        {
            return;
        }

        SelectedScriptGroup?.Projects.Remove(item);
        _snackbarService.Show(
            "Script configuration removed successfully",
            $"The associated configuration of {item.Name} has been removed",
            ControlAppearance.Success,
            null,
            TimeSpan.FromSeconds(2)
        );
    }

    [RelayCommand]
    public void OnOpenScriptFolder(ScriptGroupProject? item)
    {
        if (item == null)
        {
            return;
        }

        try
        {
            string? path = null;
            switch (item.Type)
            {
                case "Javascript":
                    path = Path.Combine(Global.ScriptPath(), item.FolderName);
                    break;
                case "KeyMouse":
                    path = Global.Absolute(@"User\KeyMouseScript");
                    break;
                case "Pathing":
                    path = Path.Combine(MapPathingViewModel.PathJsonPath, item.FolderName);
                    break;
            }

            if (path != null && Directory.Exists(path))
            {
                Process.Start("explorer.exe", path);
            }
            else
            {
                _snackbarService.Show("Open failed", "Directory does not exist", ControlAppearance.Caution, null, TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to open script directory");
            _snackbarService.Show("Open failed", e.Message, ControlAppearance.Danger, null, TimeSpan.FromSeconds(3));
        }
    }
    private void ScriptGroupsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (ScriptGroup newItem in e.NewItems)
            {
                newItem.Projects.CollectionChanged += ScriptProjectsCollectionChanged;
                foreach (var project in newItem.Projects)
                {
                    project.PropertyChanged += ScriptProjectsPChanged;
                }
            }
        }

        if (e.OldItems != null)
        {
            foreach (ScriptGroup oldItem in e.OldItems)
            {
                foreach (var project in oldItem.Projects)
                {
                    project.PropertyChanged -= ScriptProjectsPChanged;
                }

                oldItem.Projects.CollectionChanged -= ScriptProjectsCollectionChanged;
            }
        }

        // Supplementary sorting field
        var i = 1;
        foreach (var group in ScriptGroups)
        {
            group.Index = i++;
        }

        // Save configuration group configuration
        foreach (var group in ScriptGroups)
        {
            WriteScriptGroup(group);
        }
    }

    private void ScriptProjectsPChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var group in ScriptGroups)
        {
            WriteScriptGroup(group);
        }
    }

    private void ScriptProjectsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Supplementary sorting field
        if (SelectedScriptGroup is { Projects.Count: > 0 })
        {
            var i = 1;
            foreach (var project in SelectedScriptGroup.Projects)
            {
                project.Index = i++;
            }
        }

        // Save configuration group configuration
        if (SelectedScriptGroup != null)
        {
            WriteScriptGroup(SelectedScriptGroup);
        }
    }


    /// <summary>
    /// Write the configuration group to the file, throwing an exception if it fails.
    /// </summary>
    private void SaveScriptGroupFile(ScriptGroup scriptGroup)
    {
        if (!Directory.Exists(ScriptGroupPath))
        {
            Directory.CreateDirectory(ScriptGroupPath);
        }

        var file = Path.Combine(ScriptGroupPath, $"{scriptGroup.Name}.json");
        scriptGroup.WriteToFileAtomically(file);
    }

    private void WriteScriptGroup(ScriptGroup scriptGroup)
    {
        try
        {
            SaveScriptGroupFile(scriptGroup);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to save configuration group configuration");
            _snackbarService.Show(
                "Failed to save configuration group configuration",
                $"{scriptGroup.Name} Save failed!",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(3)
            );
        }
    }

    private static void SetProjectNextFlagFromSchedule(ScriptGroup group)
    {
        var nst = RootConfig.NextScheduledTask.Find(item => item.Item1 == group.Name);
        foreach (var item in group.Projects)
        {
            item.NextFlag = false;
            if (nst != default)
            {
                if (nst.Item2 == item.Index && nst.Item3 == item.FolderName && nst.Item4 == item.Name)
                {
                    item.NextFlag = true;
                }
            }
        }
    }

    private void ReadScriptGroup()
    {
        try
        {
            if (!Directory.Exists(ScriptGroupPath))
            {
                Directory.CreateDirectory(ScriptGroupPath);
            }

            ScriptGroups.Clear();
            var files = Directory.GetFiles(ScriptGroupPath, "*.json");
            List<ScriptGroup> groups = [];
            foreach (var file in files)
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var group = ScriptGroup.FromJson(json);
                    SetProjectNextFlagFromSchedule(group);
                    if (group.Name == _config.NextScriptGroupName)
                    {
                        group.NextFlag = true;
                    }
                    groups.Add(group);
                }
                catch (Exception e)
                {
                    _logger.LogDebug(e, "Failed while reading single configuration group configuration");
                    _snackbarService.Show(
                        "Failed to read configuration group configuration",
                        "Failed to read configuration group configuration:" + e.Message,
                        ControlAppearance.Danger,
                        null,
                        TimeSpan.FromSeconds(3)
                    );
                }
            }

            // Sort by index
            groups.Sort((a, b) => a.Index.CompareTo(b.Index));
            foreach (var group in groups)
            {
                ScriptGroups.Add(group);
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed while reading configuration group configuration");
            _snackbarService.Show(
                "Failed to read configuration group configuration",
                "Failed to read configuration group configuration!",
                ControlAppearance.Danger,
                null,
                TimeSpan.FromSeconds(3)
            );
        }
    }

    [RelayCommand]
    public void OnGoToScriptGroupUrl()
    {
        Process.Start(new ProcessStartInfo("https://www.bettergi.com/feats/autos/dispatcher.html") { UseShellExecute = true });
    }

    [RelayCommand]
    public void OnImportScriptGroup(string scriptGroupExample)
    {
        ScriptGroup group = new();
        if ("AutoCrystalflyExampleGroup" == scriptGroupExample)
        {
            group.Name = "Crystal butterfly sample group";
            group.AddProject(new ScriptGroupProject(new ScriptProject("AutoCrystalfly")));
        }

        if (ScriptGroups.Any(x => x.Name == group.Name))
        {
            _snackbarService.Show(
                "Configuration group already exists",
                $"Configuration group {group.Name} already exists, please do not add it again.",
                ControlAppearance.Caution,
                null,
                TimeSpan.FromSeconds(2)
            );
            return;
        }

        ScriptGroups.Add(group);
    }

    [RelayCommand]
    public async Task OnStartScriptGroupAsync()
    {
        if (SelectedScriptGroup == null)
        {
            _snackbarService.Show(
                "No configuration group selected",
                "Please select a configuration group first",
                ControlAppearance.Caution,
                null,
                TimeSpan.FromSeconds(2)
            );
            return;
        }

        RunnerContext.Instance.Reset();
        await new TaskRunner().RunThreadAsync((runtime, ct) =>
            _scriptService.RunMulti(runtime, GetNextProjects(SelectedScriptGroup), SelectedScriptGroup.Name, ct));
    }

    [RelayCommand]
    public void OnOpenScriptGroupSettings()
    {
        if (SelectedScriptGroup == null)
        {
            return;
        }

        // var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        // {
        //     Content = new ScriptGroupConfigView(SelectedScriptGroup.Config),
        //     Title = "Configuration Group Settings"
        // };
        //
        // await uiMessageBox.ShowDialogAsync();

        var dialogWindow = new FluentWindow
        {
            Title = "Config Group Settings",
            Content = new ScriptGroupConfigView(new ScriptGroupConfigViewModel(_config, SelectedScriptGroup.Config)),
            Width = 800,
            Height = 600,
            MinWidth = 800,
            MaxWidth = 800,
            MinHeight = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = WindowBackdropType.Auto,
        };
        dialogWindow.SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(dialogWindow);

        // var dialogWindow = new WpfUiWindow(new ScriptGroupConfigView(SelectedScriptGroup.Config))
        // {
        //     Title = "Configuration Group Settings"
        // };

        // show dialog
        var result = dialogWindow.ShowDialog();

        // if (result == true)
        // {
        //     //The user clicked OK or Close
        // }

        WriteScriptGroup(SelectedScriptGroup);
    }

    public static List<ScriptGroup> GetNextScriptGroups(List<ScriptGroup> groups)
    {
        if (groups.Where(g => g.NextFlag).Count() > 0)
        {
            List<ScriptGroup> ng = new();
            bool start = false;
            foreach (var group in groups)
            {
                if (group.NextFlag)
                {
                    start = true;
                    group.NextFlag = false;
                    RootConfig.NextScriptGroupName = String.Empty;
                }

                if (start)
                {
                    ng.Add(group);
                }
            }

            return ng;
        }

        return groups;
    }

    public static List<ScriptGroupProject> GetNextProjects(ScriptGroup group)
    {
        SetProjectNextFlagFromSchedule(group);
        List<ScriptGroupProject> ls = new List<ScriptGroupProject>();
        if (group.Projects.Where(g => g.NextFlag ?? false).Count() > 0)
        {
            bool start = false;
            foreach (var item in group.Projects)
            {
                if (item.NextFlag ?? false)
                {
                    start = true;
                }

                if (!start)
                {
                    item.SkipFlag = true;
                }
                ls.Add(item);
            }

            if (!start)
            {
                ls.AddRange(group.Projects);
            }

            //After taking it out, clear it and set the status
            if (start)
            {
                List<ValueTuple<string, int, string, string>> nextScheduledTask = RootConfig.NextScheduledTask;
                foreach (var item in nextScheduledTask)
                {
                    if (item.Item1 == group.Name)
                    {
                        nextScheduledTask.Remove(item);
                        break;
                    }
                }

                foreach (var item in group.Projects)
                {
                    item.NextFlag = false;
                }
            }

            return ls;
        }

        return group.Projects.Select(g => g).ToList();
    }

    [RelayCommand]
    public async Task OnStartMultiScriptGroupAsync()
    {
        // Create a StackPanel to contain the Select All button and CheckBox for all configuration groups
        var stackPanel = new StackPanel();
        var checkBoxes = new Dictionary<ScriptGroup, CheckBox>();


        var loopCheckBox = new CheckBox
        {
            Content = "cycle",
        };


        // Create a select all button
        var selectAllCheckBox = new CheckBox
        {
            Content = "Select All",
            IsThreeState = true
        };
        selectAllCheckBox.Checked += (s, e) =>
        {
            foreach (var checkBox in checkBoxes.Values)
            {
                checkBox.IsChecked = true;
            }
        };
        selectAllCheckBox.Unchecked += (s, e) =>
        {
            foreach (var checkBox in checkBoxes.Values)
            {
                checkBox.IsChecked = false;
            }
        };
        selectAllCheckBox.Indeterminate += (s, e) =>
        {
            if (checkBoxes.Values.All(cb => cb.IsChecked == true))
            {
                selectAllCheckBox.IsChecked = false;
            }
            else if (checkBoxes.Values.All(cb => cb.IsChecked == false))
            {
                selectAllCheckBox.IsChecked = true;
            }
        };

        stackPanel.Children.Add(loopCheckBox);
        stackPanel.Children.Add(selectAllCheckBox);

        // Add dividing line
        var separator = new Separator
        {
            Margin = new Thickness(0, 4, 0, 4)
        };
        stackPanel.Children.Add(separator);

        // Create a CheckBox for each configuration group
        foreach (var scriptGroup in ScriptGroups)
        {
            if (scriptGroup.Config.PathingConfig.HideOnRepeat)
            {
                continue;
            }
            var checkBox = new CheckBox
            {
                Content = scriptGroup.Name,
                Tag = scriptGroup
            };
            checkBoxes[scriptGroup] = checkBox;
            stackPanel.Children.Add(checkBox);

            checkBox.Checked += (s, e) => UpdateSelectAllCheckBoxState();
            checkBox.Unchecked += (s, e) => UpdateSelectAllCheckBoxState();
        }

        void UpdateSelectAllCheckBoxState()
        {
            int checkedCount = checkBoxes.Values.Count(cb => cb.IsChecked == true);
            if (checkedCount == 0)
            {
                selectAllCheckBox.IsChecked = false;
            }
            else if (checkedCount == checkBoxes.Count)
            {
                selectAllCheckBox.IsChecked = true;
            }
            else
            {
                selectAllCheckBox.IsChecked = null;
            }
        }

        var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Select the configuration group that needs to be executed",
            Content = new ScrollViewer
            {
                Content = stackPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 300 // Set fixed height
            },
            CloseButtonText = "Close",
            PrimaryButtonText = "Confirm execution",
            Owner = Application.Current.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        WindowHelper.CenterOnVisibleOwner(uiMessageBox);

        var result = await uiMessageBox.ShowDialogAsync();
        if (result == MessageBoxResult.Primary)
        {
            var selectedGroups = checkBoxes
                .Where(kv => kv.Value.IsChecked == true)
                .Select(kv => kv.Key)
                .ToList();

            if (selectedGroups.Count == 0)
            {
                _snackbarService.Show(
                    "No configuration group selected",
                    "Please select at least one configuration group to execute",
                    ControlAppearance.Caution,
                    null,
                    TimeSpan.FromSeconds(3)
                );
                return;
            }
            await StartGroups(selectedGroups, loopCheckBox.IsChecked ?? false);
        }
    }

    private void SelectAllCheckBox_Indeterminate(object sender, RoutedEventArgs e)
    {
        throw new NotImplementedException();
    }

    public async Task OnStartMultiScriptGroupWithNamesAsync(params string[] names)
    {
        if (ScriptGroups.Count == 0)
        {
            ReadScriptGroup();
        }
        List<ScriptGroup> scriptGroups = new List<ScriptGroup>();
        foreach (var name in names)
        {
            try
            {
                var group = ScriptGroups.First(x => x.Name == name);
                scriptGroups.Add(group);
            }
            catch (InvalidOperationException)
            {
                _logger.LogWarning("The configuration group name passed in does not exist:{Name}", name);
            }
        }

        if (scriptGroups.Count > 0)
        {
            await StartGroups(scriptGroups);
        }
        else
        {
            _logger.LogWarning("The configuration group that needs to be executed is empty");
        }
    }

    /// <summary>
    /// Continuously execute selected configuration groups within a separate task scope.
    /// </summary>
    public async Task StartGroups(List<ScriptGroup> scriptGroups, bool loop = false)
    {
        _logger.LogInformation("Start continuous execution of selected configuration group:{Names}", string.Join(",", scriptGroups.Select(x => x.Name)));
        await new TaskRunner().RunThreadAsync(async (runtime, ct) =>
        {
            RunnerContext.Instance.IsContinuousRunGroup = true;
            try
            {
                await StartGroupsCore(runtime, scriptGroups, loop, ct);
            }
            finally
            {
                RunnerContext.Instance.Reset();
            }
        });
    }

    /// <summary>
    /// Reuse the same top-level operating environment and cancel the token to perform one or more configuration group loops.
    /// </summary>
    /// The running environment of the top-level task to which <param name="runtime"> belongs</param>
    /// <param name="scriptGroups">Configuration group </param> to be executed
    /// <param name="loop">Whether to loop </param>
    /// Cancellation token </param> of the top-level task to which <param name="ct"> belongs
    private async Task StartGroupsCore(GameRuntime runtime, List<ScriptGroup> scriptGroups, bool loop, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var sg = GetNextScriptGroups(scriptGroups);
            foreach (var scriptGroup in sg)
            {
                ct.ThrowIfCancellationRequested();
                await _scriptService.RunMulti(runtime, GetNextProjects(scriptGroup), scriptGroup.Name, ct);
                await Task.Delay(2000, ct);
            }

            if (!loop)
            {
                return;
            }
        }
    }
}
