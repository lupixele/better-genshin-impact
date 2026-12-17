using System;
using System.ComponentModel;
using BetterGenshinImpact.Core.Config;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>
///     Draft settings page for a single set of ncnn tuning parameters: holding a copy of <see cref="NcnnTuningSettings" /> and a saved baseline,
///     Provides dirty checking and "restore default". The three sets (detection/identification/YOLO) are independent instances and do not affect each other.
/// </summary>
public partial class NcnnTuningViewModel : ObservableObject
{
    private NcnnTuningSettings _baseline;

    public NcnnTuningViewModel(string title, string description, NcnnTuningSettings baseline)
    {
        Title = title;
        Description = description;
        _baseline = baseline.NormalizedCopy();
        Settings = baseline.NormalizedCopy();
        Settings.PropertyChanged += SettingsChanged;
    }

    public string Title { get; }

    public string Description { get; }

    /// <summary>Bindable draft parameters (XAML direct binding <c>DetTuning.Settings.UseFp16Packed</c>). </summary>
    public NcnnTuningSettings Settings { get; }

    public bool HasChanges => !Settings.Equals(_baseline);

    public string ChangeSummary => HasChanges ? "Modified" : "Same as saved";

    /// <summary>INT8 Only the corresponding quantitative model is truly effective. The UI uses this prompt to avoid misleading. </summary>
    public string Int8Hint => "Requires int8 quantized model; unquantized model will not become faster by enabling it.";

    public string PackingHint => "Packing layout only brings benefits on platforms that support packaging, such as ARM, and x86 graphics cards usually have no changes.";

    public string PixelInputHint => "Pixel direct input saves a CHW floating point write, but requires the model input to be 0–255 (with built-in normalization), which is turned off by default.";

    /// <summary>Restore this set of parameters to ncnn default values ​​(does not affect the other two sets). </summary>
    [RelayCommand]
    private void ResetToDefault() => Settings.CopyFrom(NcnnTuningSettings.CreateDefault(_baseline.Threads));

    /// <summary> Mark the current draft as a saved baseline (called after successful application). </summary>
    public void AcceptBaseline()
    {
        _baseline = Settings.NormalizedCopy();
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(ChangeSummary));
    }

    /// <summary>Reset draft and baseline with external values ​​(called after configuration reload). </summary>
    public void Reload(NcnnTuningSettings baseline)
    {
        _baseline = baseline.NormalizedCopy();
        Settings.CopyFrom(baseline);
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(ChangeSummary));
    }

    public NcnnTuningSettings Snapshot() => Settings.NormalizedCopy();

    private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(ChangeSummary));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Any field changes (the main ViewModel refreshes the bottom summary and button status accordingly). </summary>
    public event EventHandler? Changed;
}
