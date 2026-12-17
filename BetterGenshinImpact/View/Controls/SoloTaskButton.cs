using BetterGenshinImpact.ViewModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// The startup and instance management buttons are uniformly used on independent task pages.
/// The control is only responsible for displaying the state, and task operations are still completed by ViewModel commands.
/// </summary>
public sealed class SoloTaskButton : Button
{
    /// <summary>
    /// Create a standalone task button and use WPF binding to project the state object to the underlying button property.
    /// </summary>
    public SoloTaskButton()
    {
        // Derived controls will not automatically hit the implicit style keyed by the WPF-UI Button type, and need to explicitly reference the base class style.
        SetResourceReference(StyleProperty, typeof(Button));
        SetBinding(ContentProperty, new Binding($"{nameof(State)}.{nameof(SoloTaskButtonState.ButtonText)}")
        {
            RelativeSource = RelativeSource.Self,
            FallbackValue = "Start",
            TargetNullValue = "Start"
        });
        SetBinding(IsEnabledProperty, new Binding($"{nameof(State)}.{nameof(SoloTaskButtonState.CanInteract)}")
        {
            RelativeSource = RelativeSource.Self,
            FallbackValue = false
        });
        SetBinding(CommandProperty, new Binding(nameof(ActionCommand))
        {
            RelativeSource = RelativeSource.Self
        });
        SetBinding(CommandParameterProperty, new Binding($"{nameof(State)}.{nameof(SoloTaskButtonState.TaskId)}")
        {
            RelativeSource = RelativeSource.Self
        });
    }

    /// <summary>
    /// Buttons display state-dependent properties.
    /// </summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State),
        typeof(SoloTaskButtonState),
        typeof(SoloTaskButton),
        new PropertyMetadata(null));

    /// <summary>
    /// Unified management of command dependency attributes.
    /// </summary>
    public static readonly DependencyProperty ActionCommandProperty = DependencyProperty.Register(
        nameof(ActionCommand),
        typeof(ICommand),
        typeof(SoloTaskButton),
        new PropertyMetadata(null));

    /// <summary>
    /// Display status corresponding to the current button.
    /// </summary>
    public SoloTaskButtonState? State
    {
        get => (SoloTaskButtonState?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    /// <summary>
    /// A unified management command that receives an independent task ID (string) parameter.
    /// </summary>
    public ICommand? ActionCommand
    {
        get => (ICommand?)GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

}
