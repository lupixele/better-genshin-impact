using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.KeyMacro;
using BetterGenshinImpact.Model;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace BetterGenshinImpact.Service.KeyMacro;

/// <summary>
/// Read and write the key macro directory User/BgiMacro. Each txt file is a macro and the file name is the name.
/// Anti-shake writing after interface modification; monitoring directory, external modification, addition, deletion and anti-shake loading. All methods are called on the UI thread
/// </summary>
public sealed class KeyMacroStore
{
    /// <summary>
    /// Maximum name length
    /// </summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// Anti-shake time for writing files after interface modification
    /// </summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Anti-shake time for reloading after monitoring external modifications
    /// </summary>
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Macro file encoding: UTF-8 without BOM
    /// </summary>
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// Device name reserved by Windows, cannot be used as file name
    /// </summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly ILogger<KeyMacroStore> _logger;

    /// <summary>
    /// The UI thread to which it belongs
    /// </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// Macros that have not been written to the file after the interface has been modified
    /// </summary>
    private readonly HashSet<KeyMacroDefinition> _dirty = [];

    /// <summary>
    /// The last content read or written for each file. When the monitored changes are the same as it, it means that they were written by themselves, ignore them.
    /// </summary>
    private readonly Dictionary<string, string> _knownContents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Write debounce timer
    /// </summary>
    private readonly DispatcherTimer _saveTimer;

    /// <summary>
    /// Reload anti-shake timer
    /// </summary>
    private readonly DispatcherTimer _reloadTimer;

    /// <summary>
    /// Directory monitoring
    /// </summary>
    private FileSystemWatcher? _watcher;

    /// <summary>
    /// Has it been loaded?
    /// </summary>
    private bool _loaded;

    /// <summary>
    /// The file content is being written into the macro definition, and attribute changes at this time do not trigger saving.
    /// </summary>
    private bool _applyingFile;

    /// <summary>
    /// Macro directory
    /// </summary>
    public string DirectoryPath { get; } = Global.Absolute(@"User\BgiMacro");

    /// <summary>
    /// All macros, sorted by name
    /// </summary>
    public ObservableCollection<KeyMacroDefinition> Macros { get; } = [];

    /// <summary>
    /// Create macro directory storage
    /// </summary>
    public KeyMacroStore(ILogger<KeyMacroStore> logger)
    {
        _logger = logger;
        _dispatcher = Application.Current.Dispatcher;
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            Flush();
        };
        _reloadTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = ReloadDelay };
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            Reload();
        };
    }

    /// <summary>
    /// When called for the first time, a directory is created, all macros are loaded, and monitoring is started; subsequent calls have no effect.
    /// </summary>
    public void EnsureLoaded()
    {
        _dispatcher.VerifyAccess();
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to create key macro directory: {Path}", DirectoryPath);
            return;
        }

        Reload();
        StartWatcher();
    }

    /// <summary>
    /// Rescan directories, synchronizing with in-memory macros. Modifications that have not been saved on the interface will take priority and will not be overwritten by the file content.
    /// </summary>
    public void Reload()
    {
        _dispatcher.VerifyAccess();
        string[] files;
        try
        {
            files = Directory.Exists(DirectoryPath)
                ? Directory.GetFiles(DirectoryPath, "*.txt", SearchOption.TopDirectoryOnly)
                : [];
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to read key macro directory: {Path}", DirectoryPath);
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            seen.Add(file);
            string content;
            try
            {
                content = File.ReadAllText(file, Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The file may be being written by another program. Keep the existing content and read it again the next time it changes.
                _logger.LogDebug(e, "Failed to read key macro file: {Path}", file);
                continue;
            }

            var existing = Find(file);
            if (existing == null)
            {
                var definition = new KeyMacroDefinition
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    FilePath = file
                };
                Apply(definition, KeyMacroFileFormat.Parse(content));
                _knownContents[file] = content;
                Insert(definition);
                continue;
            }

            if (_dirty.Contains(existing))
            {
                continue;
            }

            if (_knownContents.TryGetValue(file, out var known) && known == content)
            {
                continue;
            }

            Apply(existing, KeyMacroFileFormat.Parse(content));
            _knownContents[file] = content;
        }

        // The file has been deleted or the macro has been renamed and removed from the list
        foreach (var removed in Macros.Where(m => !seen.Contains(m.FilePath)).ToList())
        {
            Remove(removed);
        }
    }

    /// <summary>
    /// Immediately write all unsaved changes
    /// </summary>
    public void Flush()
    {
        foreach (var definition in _dirty.ToList())
        {
            Save(definition);
        }

        _dirty.Clear();
    }

    /// <summary>
    /// Create a new macro and write it to a file
    /// </summary>
    /// <param name="baseName">Name, if the name is the same, the serial number </param> will be automatically added.
    /// <param name="mode">Trigger method</param>
    /// <param name="script">Script</param>
    /// <returns>New macro</returns>
    /// <exception cref="IOException">Failed to write file</exception>
    public KeyMacroDefinition Create(string baseName, KeyMacroTriggerMode mode, string script)
    {
        return CreateCore(new KeyMacroFileContent(string.Empty, HotKeyTypeEnum.KeyboardMonitor, mode, true, script), baseName);
    }

    /// <summary>
    /// Copy the macro. Shortcut keys are not copied to avoid conflicts with the original macro.
    /// </summary>
    /// <param name="source">Macro to copy</param>
    /// <returns>New copy</returns>
    public KeyMacroDefinition Duplicate(KeyMacroDefinition source)
    {
        return CreateCore(new KeyMacroFileContent(string.Empty, source.HotkeyType, source.TriggerMode, source.Enabled, source.Script),
            source.Name + "copy");
    }

    /// <summary>
    /// Import macro file: Copy it to the macro directory, and automatically add a serial number if the name is the same. The imported shortcut keys are cleared to avoid conflicts with existing shortcut keys on the machine.
    /// </summary>
    /// <param name="paths">txt file path</param>
    /// <returns>Successfully imported macros</returns>
    public IReadOnlyList<KeyMacroDefinition> Import(IEnumerable<string> paths)
    {
        var imported = new List<KeyMacroDefinition>();
        foreach (var path in paths)
        {
            try
            {
                var content = KeyMacroFileFormat.Parse(File.ReadAllText(path, Encoding.UTF8));
                imported.Add(CreateCore(content with { Hotkey = string.Empty }, Path.GetFileNameWithoutExtension(path)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(e, "Failed to import key macro: {Path}", path);
            }
        }

        return imported;
    }

    /// <summary>
    /// Rename macro and also rename file
    /// </summary>
    /// <param name="definition">Macro to be renamed</param>
    /// <param name="newName">New name</param>
    /// <param name="error">Failure reason</param>
    /// <returns>Success</returns>
    public bool TryRename(KeyMacroDefinition definition, string newName, out string? error)
    {
        newName = newName.Trim();
        if (newName == definition.Name)
        {
            error = null;
            return true;
        }

        error = ValidateName(newName, definition);
        if (error != null)
        {
            return false;
        }

        // First write the modifications to be written to the original file, and then move
        if (_dirty.Remove(definition))
        {
            Save(definition);
        }

        var newPath = Path.Combine(DirectoryPath, newName + ".txt");
        try
        {
            File.Move(definition.FilePath, newPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = $"Rename failed: {e.Message}";
            return false;
        }

        if (_knownContents.Remove(definition.FilePath, out var content))
        {
            _knownContents[newPath] = content;
        }

        definition.FilePath = newPath;
        definition.Name = newName;
        // After renaming, reorder by new name. Use Move instead of removing and then inserting, so subscribers won't mistakenly think the macro has been deleted.
        var oldIndex = Macros.IndexOf(definition);
        var newIndex = 0;
        foreach (var other in Macros)
        {
            if (!ReferenceEquals(other, definition)
                && string.Compare(other.Name, newName, StringComparison.CurrentCultureIgnoreCase) <= 0)
            {
                newIndex++;
            }
        }

        if (oldIndex >= 0 && oldIndex != newIndex)
        {
            Macros.Move(oldIndex, newIndex);
        }

        return true;
    }

    /// <summary>
    /// Delete Macro: File moved to Recycle Bin
    /// </summary>
    /// <param name="definition">Macro to delete</param>
    /// <exception cref="IOException">Deletion failed</exception>
    public void Delete(KeyMacroDefinition definition)
    {
        _dirty.Remove(definition);
        if (File.Exists(definition.FilePath))
        {
            // Microsoft.VisualBasic.FileIO and System.IO have the same type (SearchOption), write the full name here
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(definition.FilePath,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }

        _knownContents.Remove(definition.FilePath);
        Remove(definition);
    }

    /// <summary>
    /// Check if the name is available
    /// </summary>
    /// <param name="name">Name</param>
    /// <param name="self">The macro being renamed will exclude itself when checking for duplicate names </param>
    /// <returns>The reason for unavailability, return null</returns> when available
    public string? ValidateName(string name, KeyMacroDefinition? self)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name cannot be empty";
        }

        if (name.Length > MaxNameLength)
        {
            return $"Name cannot exceed {MaxNameLength} characters";
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return "名称不能包含 \\ / : * ? \" < > | 等字符";
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            return "Name cannot end with dot or space";
        }

        if (ReservedNames.Contains(name))
        {
            return "The name cannot use a system reserved name";
        }

        var exists = Macros.Any(m => !ReferenceEquals(m, self) && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
                     || (!string.Equals(self?.Name, name, StringComparison.OrdinalIgnoreCase)
                         && File.Exists(Path.Combine(DirectoryPath, name + ".txt")));
        return exists ? "A macro with the same name already exists" : null;
    }

    /// <summary>
    /// Create new macro file based on content
    /// </summary>
    private KeyMacroDefinition CreateCore(KeyMacroFileContent content, string baseName)
    {
        EnsureLoaded();
        var name = GetUniqueName(baseName);
        var definition = new KeyMacroDefinition
        {
            Name = name,
            FilePath = Path.Combine(DirectoryPath, name + ".txt")
        };
        Apply(definition, content);
        var text = KeyMacroFileFormat.Format(definition);
        File.WriteAllText(definition.FilePath, text, Utf8NoBom);
        _knownContents[definition.FilePath] = text;
        Insert(definition);
        return definition;
    }

    /// <summary>
    /// Generate non-duplicate names: clean up illegal characters and add serial numbers when names are duplicated.
    /// </summary>
    private string GetUniqueName(string baseName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(baseName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (cleaned.Length == 0 || ReservedNames.Contains(cleaned))
        {
            cleaned = "Key macro";
        }

        if (cleaned.Length > MaxNameLength - 4)
        {
            cleaned = cleaned[..(MaxNameLength - 4)];
        }

        var name = cleaned;
        for (var i = 2; ValidateName(name, null) != null; i++)
        {
            name = $"{cleaned} {i}";
        }

        return name;
    }

    /// <summary>
    /// Write the file content into the macro definition, and attribute changes during the period will not trigger saving.
    /// </summary>
    private void Apply(KeyMacroDefinition definition, KeyMacroFileContent content)
    {
        _applyingFile = true;
        try
        {
            definition.Hotkey = content.Hotkey;
            definition.HotkeyType = content.HotkeyType;
            definition.TriggerMode = content.TriggerMode;
            definition.Enabled = content.Enabled;
            definition.Script = content.Script;
        }
        finally
        {
            _applyingFile = false;
        }
    }

    /// <summary>
    /// Write a macro to a file. Skip if the content is the same as last written
    /// </summary>
    private void Save(KeyMacroDefinition definition)
    {
        var text = KeyMacroFileFormat.Format(definition);
        if (_knownContents.TryGetValue(definition.FilePath, out var known) && known == text)
        {
            return;
        }

        try
        {
            File.WriteAllText(definition.FilePath, text, Utf8NoBom);
            _knownContents[definition.FilePath] = text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(e, "Failed to save key macro '{Name}': {Message}", definition.Name, e.Message);
        }
    }

    /// <summary>
    /// Find loaded macros by file path
    /// </summary>
    private KeyMacroDefinition? Find(string path)
    {
        return Macros.FirstOrDefault(m => string.Equals(m.FilePath, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Sort inserts by name, and subscribe to modifications
    /// </summary>
    private void Insert(KeyMacroDefinition definition)
    {
        definition.PropertyChanged += OnDefinitionPropertyChanged;
        Macros.Insert(GetSortedIndex(definition.Name), definition);
    }

    /// <summary>
    /// Remove from list and unsubscribe
    /// </summary>
    private void Remove(KeyMacroDefinition definition)
    {
        definition.PropertyChanged -= OnDefinitionPropertyChanged;
        _dirty.Remove(definition);
        Macros.Remove(definition);
    }

    /// <summary>
    /// The insertion position of the name in the sorted list
    /// </summary>
    private int GetSortedIndex(string name)
    {
        var index = 0;
        while (index < Macros.Count && string.Compare(Macros[index].Name, name, StringComparison.CurrentCultureIgnoreCase) <= 0)
        {
            index++;
        }

        return index;
    }

    /// <summary>
    /// Anti-shake writing after modifying the macro definition in the interface. Names are handled by TryRename and are not saved here
    /// </summary>
    private void OnDefinitionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_applyingFile || sender is not KeyMacroDefinition definition || e.PropertyName == nameof(KeyMacroDefinition.Name))
        {
            return;
        }

        _dirty.Add(definition);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>
    /// Monitor the macro directory, anti-shake and reload after changes
    /// </summary>
    private void StartWatcher()
    {
        try
        {
            _watcher = new FileSystemWatcher(DirectoryPath, "*.txt")
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            FileSystemEventHandler onChanged = (_, _) => _dispatcher.BeginInvoke(ScheduleReload);
            _watcher.Changed += onChanged;
            _watcher.Created += onChanged;
            _watcher.Deleted += onChanged;
            _watcher.Renamed += (_, _) => _dispatcher.BeginInvoke(ScheduleReload);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception e)
        {
            // Monitoring failure only affects the automatic loading of external modifications, and will still be rescanned when switching to the key macro page.
            _logger.LogWarning(e, "Failed to monitor key macro directory: {Path}", DirectoryPath);
        }
    }

    /// <summary>
    /// Restart loading anti-shake timing
    /// </summary>
    private void ScheduleReload()
    {
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }
}
