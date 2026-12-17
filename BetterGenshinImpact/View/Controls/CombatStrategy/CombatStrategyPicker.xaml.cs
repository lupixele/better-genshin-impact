using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.ViewModel.Controls.CombatStrategy;
using Wpf.Ui;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>Combat strategy trigger area and pop-up layer host; only responsible for dependent attribute synchronization and life cycle. </summary>
public partial class CombatStrategyPicker : UserControl
{
    /// <summary>Policy string, written back to the host bidirectionally by default. </summary>
    public static readonly DependencyProperty StrategyProperty = DependencyProperty.Register(nameof(Strategy), typeof(string),
        typeof(CombatStrategyPicker), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            static (d, e) => ((CombatStrategyPicker)d).ViewModel.SetCurrent((string?)e.NewValue)));
    /// <summary>The policy type allowed by the entrance. </summary>
    public static readonly DependencyProperty AllowedKindsProperty = DependencyProperty.Register(nameof(AllowedKinds), typeof(CombatStrategyKind),
        typeof(CombatStrategyPicker), new PropertyMetadata(CombatStrategyKind.All,
            static (d, e) => ((CombatStrategyPicker)d).ViewModel.SetAllowedKinds((CombatStrategyKind)e.NewValue)));
    /// <summary>Canonical value, old name, or absolute path of the current policy. </summary>
    public string? Strategy { get => (string?)GetValue(StrategyProperty); set => SetValue(StrategyProperty, value); }
    /// <summary>A collection of optional types. </summary>
    public CombatStrategyKind AllowedKinds { get => (CombatStrategyKind)GetValue(AllowedKindsProperty); set => SetValue(AllowedKindsProperty, value); }
    /// <summary>Independent selector state per instance. </summary>
    public CombatStrategyPickerViewModel ViewModel { get; }

    /// <summary>Create an independent VM and retain the host's DataContext for policy dependency attribute binding. </summary>
    public CombatStrategyPicker() : this(new CombatStrategyPickerViewModel(
        () => App.GetService<KeyMouseRecordService>()!, () => App.GetService<INavigationService>()!)) { }

    /// <summary>Inject the state of each instance, and XAML constructs reusable application services by default. </summary>
    public CombatStrategyPicker(CombatStrategyPickerViewModel viewModel)
    {
        ViewModel = viewModel;
        ViewModel.StrategySelected += value => SetCurrentValue(StrategyProperty, value);
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Rehook message when page loads repeatedly. </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Attach(Application.Current?.MainWindow is { } mainWindow && Window.GetWindow(this) == mainWindow);
        ViewModel.SetCurrent(Strategy);
    }
    /// <summary>Cancel background tasks and messages when the page is unloaded. </summary>
    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.Detach();
}
