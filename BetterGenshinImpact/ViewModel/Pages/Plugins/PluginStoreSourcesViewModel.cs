using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Plugins.Store;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Store source management dialog box: List built-in sources and custom sources, add (verify index first), and delete custom sources. See Docs/design/plugin-store.md section 2.4.
/// </summary>
public sealed partial class PluginStoreSourcesViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Plugin store.
    /// </summary>
    private readonly PluginStoreService _store;

    /// <summary>
    /// Is there a download in progress; the current source cannot be deleted during this period.
    /// </summary>
    private readonly Func<bool> _isBusy;

    /// <summary>
    /// The name of the new source.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _newName = string.Empty;

    /// <summary>
    /// The index address of the new source.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _newUrl = string.Empty;

    /// <summary>
    /// Add the reason for the failure.
    /// </summary>
    [ObservableProperty]
    private string? _errorText;

    /// <summary>
    /// Whether the new source is being verified.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private bool _isAdding;

    /// <summary>
    /// Create store source management.
    /// </summary>
    /// <param name="store">Plug-in store. </param>
    /// <param name="isBusy">Is there any download in progress? </param>
    internal PluginStoreSourcesViewModel(PluginStoreService store, Func<bool> isBusy)
    {
        _store = store;
        _isBusy = isBusy;
        _store.Sources.CollectionChanged += OnSourcesChanged;
        RebuildRows();
    }

    /// <summary>
    /// Source list.
    /// </summary>
    public ObservableCollection<PluginStoreSourceRow> Rows { get; } = [];

    /// <summary>
    /// Stop tracking the source list. Called when the dialog box is closed.
    /// </summary>
    public void Dispose() => _store.Sources.CollectionChanged -= OnSourcesChanged;

    /// <summary>
    /// Verify and add the new source. After success, clear the input and switch to it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        IsAdding = true;
        ErrorText = null;
        try
        {
            var source = await _store.AddCustomSourceAsync(NewName, NewUrl);
            NewName = string.Empty;
            NewUrl = string.Empty;
            if (!_isBusy())
            {
                _store.SelectSource(source);
            }

            RebuildRows();
        }
        catch (PluginStoreException e)
        {
            ErrorText = e.Message;
        }
        catch (OperationCanceledException)
        {
            ErrorText = T("Connection timed out, please check address and network.");
        }
        finally
        {
            IsAdding = false;
        }
    }

    /// <summary>
    /// Delete custom source.
    /// </summary>
    [RelayCommand]
    private void Remove(PluginStoreSourceRow? row)
    {
        if (row is null || row.Source.IsBuiltin || (row.IsCurrent && _isBusy()))
        {
            return;
        }

        _store.RemoveCustomSource(row.Source);
        RebuildRows();
    }

    /// <summary>
    /// Can it be added: The address has been filled in and is not being verified.
    /// </summary>
    private bool CanAdd() => !IsAdding && !string.IsNullOrWhiteSpace(NewUrl);

    /// <summary>
    /// Rebuild when source list changes.
    /// </summary>
    private void OnSourcesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildRows();

    /// <summary>
    /// Rebuild rows by store's source list.
    /// </summary>
    private void RebuildRows()
    {
        Rows.Clear();
        foreach (var source in _store.Sources)
        {
            Rows.Add(new PluginStoreSourceRow(source, source == _store.CurrentSource));
        }
    }
}

/// <summary>
/// A line in store source management.
/// </summary>
/// <param name="Source">Store source. </param>
/// <param name="IsCurrent"> Whether it is the currently used source. </param>
public sealed record PluginStoreSourceRow(PluginStoreSource Source, bool IsCurrent)
{
    /// <summary>
    /// display name.
    /// </summary>
    public string Name => Source.Name;

    /// <summary>
    /// Index address.
    /// </summary>
    public string Url => Source.IndexUrl.AbsoluteUri;

    /// <summary>
    /// Category text: built-in or custom.
    /// </summary>
    public string KindText => Source.IsBuiltin ? T("built-in") : T("Custom");

    /// <summary>
    /// Whether it can be deleted: only custom sources can.
    /// </summary>
    public bool CanRemove => !Source.IsBuiltin;
}
