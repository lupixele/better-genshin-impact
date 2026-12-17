using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Windows;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Script configuration
/// </summary>
[Serializable]
public partial class ScriptConfig : ObservableObject
{
    // Automatically update script warehouse cycle (days)
    [ObservableProperty]
    private int _autoUpdateScriptRepoPeriod = 1;

    // The last time the script repository was updated
    [ObservableProperty]
    private DateTime _lastUpdateScriptRepoTime = DateTime.MinValue;

    // Whether the red dot of the script warehouse button is displayed
    [ObservableProperty]
    private bool _scriptRepoHintDotVisible = false;

    // List of subscribed script paths
    [ObservableProperty]
    private List<string> _subscribedScriptPaths = [];

    // Selected update channel name
    [ObservableProperty] private string _selectedChannelName = "";

    // Custom channel URL
    [ObservableProperty] private string _customRepoUrl = "";
    
    // Warehouse page width
    [ObservableProperty] private double _webviewWidth = 0;
    
    // Warehouse page height
    [ObservableProperty] private double _webviewHeight = 0;
    
    // Warehouse page horizontal position
    [ObservableProperty] private double _webviewLeft = 0;
    
    // Warehouse page vertical position
    [ObservableProperty] private double _webviewTop = 0;
    
    // Whether the warehouse page is maximized
    [ObservableProperty] private WindowState _webviewState = WindowState.Normal;
    
    // Have you read the Warehouse Beginner Tutorial?
    [ObservableProperty] private bool _guideStatus = false;

    // Whether to automatically update subscribed scripts on startup
    [ObservableProperty] private bool _autoUpdateSubscribedScripts = false;

    // When starting the command line, whether to automatically update the subscribed script before executing the command
    [ObservableProperty] private bool _autoUpdateBeforeCommandLineRun = false;
}
