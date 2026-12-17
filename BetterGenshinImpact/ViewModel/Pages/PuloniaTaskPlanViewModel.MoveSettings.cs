using System;
using System.Linq;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Shared settings prompt after dragging and moving: If the effective settings of the task are changed after the subtree is moved to the upper level, a non-modal prompt is displayed.
/// The user can view the details, retain the original value (write to the root of the moved subtree), or ignore it (accept inheritance at the new location).
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>The maximum number of rows to display in details, to avoid too long prompts when moving large subtrees. </summary>
    private const int MaxMoveSettingsDetailLines = 30;

    /// <summary>Setting changes caused by the latest move; empty means there are no pending prompts. </summary>
    private PuloniaMovedSettingsChange? _pendingMoveSettingsChange;

    /// <summary>Whether to display the setting change prompt after moving. </summary>
    [ObservableProperty]
    private bool _hasMoveSettingsNotice;

    /// <summary>Prompt text, such as "2 settings of 3 tasks have changed after moving". </summary>
    [ObservableProperty]
    private string _moveSettingsNoticeText = string.Empty;

    /// <summary>Change details, one setting per task per line. </summary>
    [ObservableProperty]
    private string _moveSettingsNoticeDetails = string.Empty;

    /// <summary> Whether the details are expanded. </summary>
    [ObservableProperty]
    private bool _isMoveSettingsDetailsVisible;

    /// <summary>
    /// Shows settings changes caused by movement; closes the prompt when empty.
    /// </summary>
    private void ShowMoveSettingsNotice(PuloniaMovedSettingsChange? change)
    {
        _pendingMoveSettingsChange = change;
        IsMoveSettingsDetailsVisible = false;
        if (change is null)
        {
            HasMoveSettingsNotice = false;
            MoveSettingsNoticeText = string.Empty;
            MoveSettingsNoticeDetails = string.Empty;
            return;
        }

        MoveSettingsNoticeText = $"After moving '{change.Node.Name}', {change.ChangedKeys.Count} settings of {change.ChangedTaskCount} tasks have been changed.";
        var lines = change.Details.Take(MaxMoveSettingsDetailLines).ToList();
        if (change.Details.Count > MaxMoveSettingsDetailLines)
            lines.Add($"…and {change.Details.Count - MaxMoveSettingsDetailLines} changes");
        MoveSettingsNoticeDetails = string.Join(Environment.NewLine, lines);
        HasMoveSettingsNotice = true;
    }

    /// <summary>Expand or collapse the change details. </summary>
    [RelayCommand]
    private void ToggleMoveSettingsDetails() => IsMoveSettingsDetailsVisible = !IsMoveSettingsDetailsVisible;

    /// <summary>
    /// Retain the effective settings before the move: write to the root of the moved subtree, and undo it in one step with the move; no longer write if there are other edits after the move.
    /// </summary>
    [RelayCommand]
    private void KeepMovedSettings()
    {
        if (_pendingMoveSettingsChange is not { } change)
            return;
        var document = change.Node.Document;
        if (!document.CanKeepMovedSettings(change))
            StatusMessage = "If there have been other edits after the move, the original value cannot be retained; it can be undone and moved again.";
        else if (document.KeepMovedSettings(change))
            StatusMessage = $"Pre-move {change.ChangedKeys.Count} settings have been retained on '{change.Node.Name}'.";
        else
            StatusMessage = "The settings before the move are already provided internally by the subtree and do not need to be written.";
        ShowMoveSettingsNotice(null);
    }

    /// <summary>Ignore the prompt and accept inheritance at the new location. </summary>
    [RelayCommand]
    private void DismissMoveSettingsNotice() => ShowMoveSettingsNotice(null);
}
