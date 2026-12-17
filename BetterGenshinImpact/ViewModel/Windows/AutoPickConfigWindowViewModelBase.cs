using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.Input;
using System;

namespace BetterGenshinImpact.ViewModel.Windows;

public abstract partial class AutoPickConfigWindowViewModelBase : ViewModel
{
    public event Action<bool?>? CloseRequested;

    protected void SaveAndClose(Action saveAction)
    {
        try
        {
            saveAction();
            // The list file has been modified and auto-pickup will re-read it the next time it is picked up.
            AutoPickTrigger.ReloadLists();
            CloseRequested?.Invoke(true);
        }
        catch (Exception e)
        {
            ThemedMessageBox.Error("Failed to save auto-pickup list configuration:" + e);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(false);
    }
}
