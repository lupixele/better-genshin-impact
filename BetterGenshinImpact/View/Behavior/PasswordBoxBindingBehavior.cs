using System.Windows;
using System.Windows.Controls;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary> Use Behavior to bind the memory value of PasswordBox to the view model without using post-events of business code. </summary>
public sealed class PasswordBoxBindingBehavior : Behavior<PasswordBox>
{
    /// <summary>Password-dependent properties for two-way binding. </summary>
    public static readonly DependencyProperty PasswordProperty = DependencyProperty.Register(nameof(Password), typeof(string),
        typeof(PasswordBoxBindingBehavior), new FrameworkPropertyMetadata(string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPasswordChanged));

    /// <summary>Prevent control assignment and binding writeback from recursing each other. </summary>
    private bool _updating;

    /// <summary>Only the password value passed between the control and the view model. </summary>
    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    /// <summary>Restore the initial binding value and register input writeback when attaching a control. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.PasswordChanged += OnInputChanged;
        AssociatedObject.Password = Password;
    }

    /// <summary>Unsubscribe from the event to avoid continuing to hold the control after closing the window. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.PasswordChanged -= OnInputChanged;
        base.OnDetaching();
    }

    /// <summary>Synchronize controls when dependent properties change, skipping values ​​that are already the same or are being written back. </summary>
    private static void OnPasswordChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var behavior = (PasswordBoxBindingBehavior)sender;
        if (behavior.AssociatedObject is null || behavior._updating) return;
        behavior.AssociatedObject.Password = (string?)args.NewValue ?? string.Empty;
    }

    /// <summary>User input is written back through the current binding, without replacing the Binding on the Password property. </summary>
    private void OnInputChanged(object sender, RoutedEventArgs args)
    {
        _updating = true;
        try { SetCurrentValue(PasswordProperty, AssociatedObject.Password); }
        finally { _updating = false; }
    }
}
