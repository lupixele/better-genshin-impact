using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.GameTask.AutoCombo;

/// <summary>
/// Automatic combo behavior tree floating window display and hiding service: hold the floating window singleton and manage its life cycle (reconstruction, Show/Hide)
/// </summary>
public class AutoComboTreeWindowService : Singleton<AutoComboTreeWindowService>
{
    private AutoComboTreeWindow? _window;

    /// <summary>Display behavior tree floating window (repeated call safety) </summary>
    public void Show()
    {
        // Independent tasks are called in the background thread and uniformly dispatched to the UI thread.
        UIDispatcherHelper.Invoke(() =>
        {
            if (_window is null)
            {
                _window = new AutoComboTreeWindow();
                _window.Closed += (_, _) => _window = null;
            }

            _window.Show();
        });
    }

    /// <summary>Hide the behavior tree floating window (safe when the window is not created/closed) </summary>
    public void Hide()
    {
        UIDispatcherHelper.Invoke(() =>
        {
            try
            {
                _window?.Hide();
            }
            catch
            {
                // Ignore when window is closed or released
            }
        });
    }
}
