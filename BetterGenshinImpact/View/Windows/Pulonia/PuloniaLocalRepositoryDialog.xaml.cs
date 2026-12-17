using System;
using System.ComponentModel;
using System.Windows;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>The local warehouse addition window shared by the directory and ZIP will return to registration and automatically close after success. </summary>
public partial class PuloniaLocalRepositoryDialog : FluentWindow
{
    /// <summary>The path input, import progress and adding results used in the window. </summary>
    public PuloniaLocalRepositoryDialogViewModel ViewModel { get; }

    /// <summary>Establish binding, file selection and warehouse business are handed over to the view model. </summary>
    public PuloniaLocalRepositoryDialog(PuloniaRepositoryManagementService service)
    {
        ViewModel = new PuloniaLocalRepositoryDialogViewModel(service);
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>The successful registration object will be returned after the modal addition is completed. Cancellation or failure will not return to the draft. </summary>
    public static ScriptRepositoryRegistration? Show(PuloniaRepositoryManagementService service, Window? owner)
    {
        var window = new PuloniaLocalRepositoryDialog(service) { Owner = owner ?? Application.Current.MainWindow };
        return window.ShowDialog() == true ? window.ViewModel.AddedRepository : null;
    }

    /// <summary>Only when the complete addition is successful, close the window and return the source to the management list. </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewModel.AddedRepository) && ViewModel.AddedRepository is not null)
            DialogResult = true;
    }

    /// <summary> Wait for completion during verification and writing to ensure that the warehouse registration continues to be completed after the ZIP is decompressed. </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (ViewModel.IsBusy) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>Disable the view model monitoring when closing, and subsequent progress will no longer be associated with the window. </summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        base.OnClosed(e);
    }
}
