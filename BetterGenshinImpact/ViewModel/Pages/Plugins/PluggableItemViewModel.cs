using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// A pluggable selection control: optional implementation, current selection and fallback prompts.
/// Each line of the "Function Selection" on the plug-in page uses it; the function's own setting interface (such as the OCR configuration on the settings page) can also be used, and the selections everywhere are kept synchronized through the registry.
/// </summary>
public sealed partial class PluggableItemViewModel : ObservableObject
{
    /// <summary>
    /// Pluggable capabilities registry.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// The interface is being refreshed according to the status of the registry, and selection changes during the period are not written back to the registry.
    /// </summary>
    private bool _syncing;

    /// <summary>
    /// List of optional implementations.
    /// </summary>
    public ObservableCollection<PluggableImplOption> Options { get; } = [];

    /// <summary>
    /// The currently selected implementation.
    /// </summary>
    [ObservableProperty]
    private PluggableImplOption? _selectedOption;

    /// <summary>
    /// Fallback tip: When the saved implementation is unavailable or fails to load, it indicates the currently used implementation.
    /// </summary>
    [ObservableProperty]
    private string? _fallbackText;

    /// <summary>
    /// Whether falling back to the default implementation is in progress.
    /// </summary>
    [ObservableProperty]
    private bool _hasFallback;

    /// <summary>
    /// Create a row of feature selections.
    /// </summary>
    /// <param name="registry">Pluggable capability registry. </param>
    /// <param name="descriptor">Pluggable capability. </param>
    public PluggableItemViewModel(PluggableRegistry registry, PluggableDescriptor descriptor)
    {
        _registry = registry;
        Descriptor = descriptor;
        // Implement additions and subtractions, selection changes (including changing selections on other interfaces), and refreshing when creation fails; events may come from any thread and switch back to the interface thread for processing.
        // The users are all singleton ViewModels. The subscription ends with the process and does not need to be canceled.
        _registry.Changed += (_, e) =>
        {
            if (e.PluggableId == Descriptor.Id)
            {
                _ = Application.Current?.Dispatcher.InvokeAsync(Refresh);
            }
        };
        Refresh();
    }

    /// <summary>
    /// Plugability.
    /// </summary>
    public PluggableDescriptor Descriptor { get; }

    /// <summary>
    /// display name.
    /// </summary>
    public string DisplayName => Descriptor.DisplayName;

    /// <summary>
    /// illustrate.
    /// </summary>
    public string Description => Descriptor.Description ?? string.Empty;

    /// <summary>
    /// Rebuilds options and selections according to the current state of the registry. Called on the interface thread.
    /// </summary>
    public void Refresh()
    {
        var state = _registry.GetSelection(Descriptor.Id);
        _syncing = true;
        try
        {
            Options.Clear();
            foreach (var implementation in _registry.GetImplementations(Descriptor.Id))
            {
                Options.Add(new PluggableImplOption(
                    implementation.Id,
                    $"{implementation.DisplayName} · {implementation.PluginName ?? "built-in"}",
                    false));
            }

            // The saved implementation comes from unenabled plug-ins: keep a placeholder and select it, and the original selection before the user actively changes the selection will not be lost.
            if (state is { SavedImplementationId: { } savedId, Saved: null })
            {
                var placeholder = new PluggableImplOption(savedId, $"{savedId} (Plugin not enabled)", true);
                Options.Add(placeholder);
                SelectedOption = placeholder;
            }
            else
            {
                var selectedId = state.Saved?.Id ?? state.Effective.Id;
                SelectedOption = Options.FirstOrDefault(o => o.Id == selectedId);
            }

            HasFallback = state.IsFallback;
            FallbackText = state switch
            {
                { IsFallback: true, SavedFailed: true } =>
                    $"{state.Saved!.DisplayName} failed to load, currently using {state.Effective.DisplayName}, please see the log for the reason.",
                { IsFallback: true } => $"The selected implementation is from an unenabled plugin, currently using {state.Effective.DisplayName}.",
                _ => null,
            };
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// When the user changes the implementation, the selection is saved and the new implementation is used the next time it is called.
    /// </summary>
    partial void OnSelectedOptionChanged(PluggableImplOption? value)
    {
        if (_syncing || value is null || value.IsUnavailable)
        {
            return;
        }

        // The registry then triggers Changed, and the selection controls everywhere refresh the fallback prompt accordingly.
        _registry.Select(Descriptor.Id, value.Id);
    }
}

/// <summary>
/// An item in the function selection drop-down box.
/// </summary>
/// <param name="Id">Implementation of identification. </param>
/// <param name="Text">Display text: "Display name·Source". </param>
/// <param name="IsUnavailable">Whether it is a placeholder item without plug-ins enabled. Selecting it will not save it. </param>
public sealed record PluggableImplOption(string Id, string Text, bool IsUnavailable);
