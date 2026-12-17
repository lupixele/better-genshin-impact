using BetterGenshinImpact.ViewModel.Controls;
using System.Windows.Controls;
using System.Windows;

namespace BetterGenshinImpact.View.Controls;

/// <summary> Used for the under development tab and the Komaga House placeholder screen with no content to display. </summary>
public partial class AccountRecordsEmptyState : UserControl
{
    /// <summary>The loading status reuses the watermark and replaces random placeholder text. </summary>
    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(AccountRecordsEmptyState), new PropertyMetadata(false));
    /// <summary>Whether to display the loading prompt. </summary>
    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }
    /// <summary>Manage placeholder statements independently and do not cover the data context of the page where they are located. </summary>
    public AccountRecordsEmptyStateViewModel ViewModel { get; } = new();

    /// <summary>Initialize reusable watermarks and prompt text. </summary>
    public AccountRecordsEmptyState()
    {
        InitializeComponent();
    }
}
