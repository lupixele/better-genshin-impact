using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Draft editor for synthesizing concentrated resin, the default quantity and reserved quantity are saved separately. </summary>
public partial class CraftResinEditorViewModel : ObservableObject, IResinSettingsDialogContent
{
    /// <summary>Whether to retain the specified amount of original resin. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDefaultMode), nameof(ShowKeepAmount), nameof(Summary), nameof(ValidationMessage), nameof(CanConfirm))]
    private bool _keepResin;
    /// <summary>Retain the quantity; continue to save this value when switching back to the default synthesis. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(ValidationMessage), nameof(CanConfirm))]
    private int _keepAmount;

    /// <summary> Treat old non-positive numbers as the default composition and not produce edits on opening. </summary>
    public CraftResinEditorViewModel(int minResinToKeep)
    {
        _keepResin = minResinToKeep > 0;
        // Prepare a default of 40 for first switching; the default composition still returns 0, and also avoids hiding the NumberBox from correcting 0 to 1 when initialized.
        _keepAmount = _keepResin ? minResinToKeep : 40;
    }

    /// <summary>The radio option state is synthesized according to the default quantity. Unchecking will be processed by another radio option. </summary>
    public bool IsDefaultMode { get => !KeepResin; set { if (value) KeepResin = false; } }
    /// <summary>Whether to display the reserved quantity. </summary>
    public bool ShowKeepAmount => KeepResin;
    /// <inheritdoc />
    public string Title => "Resin usage · Synthetic concentrated resin";
    /// <inheritdoc />
    public string Summary => ResinUsageText.CraftSummary(BuildValue());
    /// <inheritdoc />
    public string? ValidationMessage => KeepResin && KeepAmount is < 1 or > 999 ? "The reserved quantity must be 1–999." : null;
    /// <inheritdoc />
    public bool CanConfirm => ValidationMessage is null;

    /// <summary>Prefill 40 when you choose to keep it for the first time. Even if there is a positive number, it will be kept for user correction. </summary>
    partial void OnKeepResinChanged(bool value)
    {
        if (value && KeepAmount <= 0) KeepAmount = 40;
    }

    /// <summary>Return to the current draft; write 0 for default synthesis. </summary>
    public int BuildValue() => KeepResin ? KeepAmount : 0;
}
