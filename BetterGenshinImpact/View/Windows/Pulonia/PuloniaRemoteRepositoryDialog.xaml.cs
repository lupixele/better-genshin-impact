using System;
using System.ComponentModel;
using System.Windows;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>Independent remote warehouse addition window is only responsible for displaying drafts and returning successful registrations. </summary>
public partial class PuloniaRemoteRepositoryDialog : FluentWindow
{
    /// The draft and save status of the remote repository used by the <summary> window. </summary>
    public PuloniaRemoteRepositoryDialogViewModel ViewModel { get; }

    /// <summary>Establish data binding, and the registration operation is performed by the view model. </summary>
    public PuloniaRemoteRepositoryDialog(ScriptRepositoryStore repositories)
    {
        ViewModel = new PuloniaRemoteRepositoryDialogViewModel(repositories);
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>After the modal addition is completed, only the created warehouse will be returned, and empty will be returned when cancelled. </summary>
    public static ScriptRepositoryRegistration? Show(ScriptRepositoryStore repositories, Window? owner)
    {
        var window = new PuloniaRemoteRepositoryDialog(repositories) { Owner = owner ?? Application.Current.MainWindow };
        return window.ShowDialog() == true ? window.ViewModel.AddedRepository : null;
    }

    /// <summary>After successful saving, the modal window ends and the warehouse list is refreshed by the caller. </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewModel.AddedRepository) && ViewModel.AddedRepository is not null)
            DialogResult = true;
    }

    /// <summary>Wait for completion during registration writing to prevent the user from actually adding it after canceling. </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (ViewModel.IsBusy) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>Unlock the window's monitoring of the view model when it is closed. </summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        base.OnClosed(e);
    }
}
