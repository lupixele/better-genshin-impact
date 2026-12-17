using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Documents;
using System.Windows.Media;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Service.Notification;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows.Editable;

public class ScriptGroupProjectEditorViewModel : ObservableObject, IDisposable
{
    private readonly ScriptGroupProject _project;
    private readonly NotificationConfig _globalNotificationConfig;
    private bool _disposed;

    public bool GlobalJsNotificationEnabled 
        => _globalNotificationConfig.JsNotificationEnabled;

    public List<KeyValuePair<bool, string>> JsNotificationOptions { get; } = new()
    {
        new KeyValuePair<bool, string>(true, "enable"),
        new KeyValuePair<bool, string>(false, "Disable")
    };
    
    public bool IsJsScript => _project.Type == "Javascript";
    public bool? AllowJsNotification
    {
        get => _project.AllowJsNotification;
        set
        {
            if (!GlobalJsNotificationEnabled) return;
            _project.AllowJsNotification = value;
            OnPropertyChanged();
        }
    }
    
    public bool? AllowJsHTTP
    {
        get
        {
            return _project.AllowJsHTTP;
        }
        set
        {
            // In order to avoid misuse, AllowJsHTTP prohibits set and controls it by updating Hash.
            // When the script author updates, if the Hash changes, the http permission will be automatically disabled to avoid security risks.
            if (value == null || value == false)
            {
                _project.AllowJsHTTPHash = null;
            }
            else
            {
                _project.AllowJsHTTPHash = _project.GetHttpAllowedUrlsHash();
            }
            OnPropertyChanged();
        }
    }

    public record JsText(string Text, Brush Color);
    public List<JsText> JsHTTPInfoText
    {
        get
        {
            if (_project.Project == null)
            {
                _project.BuildScriptProjectRelation();
            }
            if (_project.Project == null)
            {
                return new List<JsText>
                {
                    new JsText("The current script project is not loaded", Brushes.Red)
                };
            }
            var urls = _project.Project.Manifest?.HttpAllowedUrls ?? [];
            if (urls.Length == 0)
            {
                return new List<JsText>
                {
                    new JsText("The current script does not need to use HTTP resources", Brushes.Green)
                };
            }
            return new List<JsText>
            {
                new JsText($"The current script uses {urls.Length} HTTP resources", Brushes.OrangeRed)
            };
        }
    }

    public record JsLine(string Text, Brush Color);

    public List<JsLine> JsHTTPInfo
    {
        get
        {
            if (_project.Project == null)
            {
                _project.BuildScriptProjectRelation();
            }
            var urls = _project.Project?.Manifest?.HttpAllowedUrls ?? [];
            var blocks = new List<JsLine>();
            foreach (var url in urls)
            {
                blocks.Add(new JsLine(url, Brushes.OrangeRed));
            }
            return blocks;
        }
    }
    
    public string Status
    {
        get => _project.Status;
        set
        {
            if (_project.Status != value)
            {
                _project.Status = value;
                OnPropertyChanged();
            }
        }
    }
    public ScriptGroupProjectEditorViewModel(ScriptGroupProject project, NotificationConfig? globalNotificationConfig = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));

        // If it is a JS script, force the project information to be reloaded every time the configuration window is opened to read the latest manifest.json
        if (_project.Type == "Javascript")
        {
            try
            {
                _project.BuildScriptProjectRelation();
            }
            catch
            {
                // Ignore loading failures to avoid being unable to open the window, and related errors will be displayed or empty on the interface.
            }
        }

        // Read the configuration root when the caller does not pass it in: This ViewModel is directly new from the interface, and there is no injection entry (see section 5 of task-context-removal.md)
        _globalNotificationConfig = globalNotificationConfig ?? BetterGenshinImpact.Service.ConfigService.Config!.NotificationConfig;
        // Monitor global configuration changes
        _project.PropertyChanged += OnProjectPropertyChanged;
    }

    private void OnProjectPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScriptGroupProject.AllowJsNotification))
        {
            OnPropertyChanged(nameof(AllowJsNotification));
        }
        if (e.PropertyName == nameof(ScriptGroupProject.AllowJsHTTPHash))
        {
            OnPropertyChanged(nameof(AllowJsHTTP));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _project.PropertyChanged -= OnProjectPropertyChanged;
    }
}
