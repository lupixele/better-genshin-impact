using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>Go to the search box when entering characters on the list, compatible with text submitted by the input method. </summary>
public sealed class TypeToSearchBehavior : Behavior<ListBox>
{
    /// <summary>The target search box depends on the property. </summary>
    public static readonly DependencyProperty SearchBoxProperty = DependencyProperty.Register(nameof(SearchBox), typeof(TextBox), typeof(TypeToSearchBehavior));
    /// <summary>Current browser search box. </summary>
    public TextBox? SearchBox { get => (TextBox?)GetValue(SearchBoxProperty); set => SetValue(SearchBoxProperty, value); }
    /// <summary>Monitor text input. </summary>
    protected override void OnAttached() => AssociatedObject.PreviewTextInput += OnTextInput;
    /// <summary>Release text input monitoring. </summary>
    protected override void OnDetaching() => AssociatedObject.PreviewTextInput -= OnTextInput;
    /// <summary>Keep the entered text and move the cursor to the end. </summary>
    private void OnTextInput(object sender, TextCompositionEventArgs e)
    {
        if (SearchBox == null || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        SearchBox.Focus();
        SearchBox.SetCurrentValue(TextBox.TextProperty, SearchBox.Text + e.Text);
        SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }
}
