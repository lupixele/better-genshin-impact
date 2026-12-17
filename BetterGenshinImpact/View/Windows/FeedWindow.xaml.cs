using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows;
using System;
using System.Windows;

namespace BetterGenshinImpact.View.Windows;

public partial class FeedWindow
{
    public FeedWindowViewModel ViewModel { get; }

    public FeedWindow(FeedWindowViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        
        this.Loaded += FeedWindow_Loaded;
        this.SourceInitialized += FeedWindow_SourceInitialized;
    }

    public FeedWindow() : this(new FeedWindowViewModel())
    {
    }

    private void FeedWindow_SourceInitialized(object? sender, EventArgs e)
    {
        // Apply the same background theme as the main window
        WindowHelper.TryApplySystemBackdrop(this);
    }

    private void FeedWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // After the window is loaded, pull the remote redemption code data
        _ = ViewModel.LoadRemoteDataAsync();
    }

    private void BtnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}