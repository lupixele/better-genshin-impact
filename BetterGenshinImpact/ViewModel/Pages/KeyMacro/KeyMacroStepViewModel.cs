using BetterGenshinImpact.GameTask.KeyMacro.Script;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Vanara.PInvoke;

namespace BetterGenshinImpact.ViewModel.Pages.KeyMacro;

/// <summary>
/// A row in the step view. Modifying any content will trigger <see cref="Changed"/>, and the corresponding macro will write back the script.
/// </summary>
public partial class KeyMacroStepViewModel : ObservableObject
{
    /// <summary>
    /// Step type options
    /// </summary>
    public static IReadOnlyList<KeyMacroOption<KeyMacroCommandKind>> KindOptions { get; } =
    [
        new(KeyMacroCommandKind.KeyPress, "button"),
        new(KeyMacroCommandKind.KeyDown, "press key"),
        new(KeyMacroCommandKind.KeyUp, "Release the key"),
        new(KeyMacroCommandKind.Click, "mouse click"),
        new(KeyMacroCommandKind.MouseDown, "mouse pressed"),
        new(KeyMacroCommandKind.MouseUp, "Release mouse"),
        new(KeyMacroCommandKind.MoveBy, "relative movement"),
        new(KeyMacroCommandKind.MoveTo, "absolute move"),
        new(KeyMacroCommandKind.Scroll, "roller"),
        new(KeyMacroCommandKind.Wait, "wait"),
        new(KeyMacroCommandKind.Comment, "Comment")
    ];

    /// <summary>
    /// Mouse key options
    /// </summary>
    public static IReadOnlyList<KeyMacroOption<KeyMacroMouseButton>> ButtonOptions { get; } =
    [
        new(KeyMacroMouseButton.Left, KeyMacroKeys.GetButtonDisplayName(KeyMacroMouseButton.Left)),
        new(KeyMacroMouseButton.Right, KeyMacroKeys.GetButtonDisplayName(KeyMacroMouseButton.Right)),
        new(KeyMacroMouseButton.Middle, KeyMacroKeys.GetButtonDisplayName(KeyMacroMouseButton.Middle)),
        new(KeyMacroMouseButton.X1, KeyMacroKeys.GetButtonDisplayName(KeyMacroMouseButton.X1)),
        new(KeyMacroMouseButton.X2, KeyMacroKeys.GetButtonDisplayName(KeyMacroMouseButton.X2))
    ];

    /// <summary>
    /// It does not affect the properties of the script content and does not trigger when changing <see cref="Changed"/>
    /// </summary>
    private static readonly HashSet<string> ViewOnlyProperties =
    [
        nameof(Index), nameof(IsKeyKind), nameof(IsButtonKind), nameof(IsClickKind), nameof(IsMoveKind),
        nameof(IsPositionVisible), nameof(IsScrollKind), nameof(IsWaitKind), nameof(IsComment), nameof(IsCommand)
    ];

    /// <summary>
    /// step type
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeyKind), nameof(IsButtonKind), nameof(IsClickKind), nameof(IsMoveKind),
        nameof(IsPositionVisible), nameof(IsScrollKind), nameof(IsWaitKind), nameof(IsComment), nameof(IsCommand))]
    private KeyMacroCommandKind _kind = KeyMacroCommandKind.KeyPress;

    /// <summary>
    /// Keys for keyboard commands, standardized names (e.g. e, lshift)
    /// </summary>
    [ObservableProperty]
    private string _keyName = "e";

    /// <summary>
    /// Mouse keys for mouse commands
    /// </summary>
    [ObservableProperty]
    private KeyMacroMouseButton _button = KeyMacroMouseButton.Left;

    /// <summary>
    /// Lateral displacement of moveby
    /// </summary>
    [ObservableProperty]
    private int _x = 100;

    /// <summary>
    /// longitudinal displacement of moveby
    /// </summary>
    [ObservableProperty]
    private int _y;

    /// <summary>
    /// Whether to specify coordinates when clicking the mouse
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPositionVisible))]
    private bool _hasPosition;

    /// <summary>
    /// moveto and abscissa coordinates with coordinate click (1920×1080 game screen coordinates), default screen center
    /// </summary>
    [ObservableProperty]
    private int _positionX = KeyMacroParser.GameWidth / 2;

    /// <summary>
    /// moveto and vertical coordinate with coordinate click (1920×1080 game screen coordinates), default screen center
    /// </summary>
    [ObservableProperty]
    private int _positionY = KeyMacroParser.GameHeight / 2;

    /// <summary>
    /// The number of scroll cells, positive numbers go up
    /// </summary>
    [ObservableProperty]
    private int _amount = 1;

    /// <summary>
    /// length of wait (milliseconds)
    /// </summary>
    [ObservableProperty]
    private int _waitMs = 100;

    /// <summary>
    /// annotation text
    /// </summary>
    [ObservableProperty]
    private string _text = string.Empty;

    /// <summary>
    /// Comments for instructions, written as end-of-line comments
    /// </summary>
    [ObservableProperty]
    private string _note = string.Empty;

    /// <summary>
    /// Display serial number, starting from 1
    /// </summary>
    [ObservableProperty]
    private int _index;

    /// <summary>
    /// Script content changes
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Whether it is a keyboard command
    /// </summary>
    public bool IsKeyKind => Kind is KeyMacroCommandKind.KeyDown or KeyMacroCommandKind.KeyUp or KeyMacroCommandKind.KeyPress;

    /// <summary>
    /// Whether it is a mouse button command
    /// </summary>
    public bool IsButtonKind => Kind is KeyMacroCommandKind.MouseDown or KeyMacroCommandKind.MouseUp or KeyMacroCommandKind.Click;

    /// <summary>
    /// Whether it is a mouse click (coordinates can be specified)
    /// </summary>
    public bool IsClickKind => Kind == KeyMacroCommandKind.Click;

    /// <summary>
    /// Whether to move the mouse relatively
    /// </summary>
    public bool IsMoveKind => Kind == KeyMacroCommandKind.MoveBy;

    /// <summary>
    /// Whether to display the game screen coordinate input box: absolute movement, or mouse click with specified coordinates
    /// </summary>
    public bool IsPositionVisible => Kind == KeyMacroCommandKind.MoveTo || (IsClickKind && HasPosition);

    /// <summary>
    /// Whether it is a roller
    /// </summary>
    public bool IsScrollKind => Kind == KeyMacroCommandKind.Scroll;

    /// <summary>
    /// Whether to wait
    /// </summary>
    public bool IsWaitKind => Kind == KeyMacroCommandKind.Wait;

    /// <summary>
    /// Whether it is a comment
    /// </summary>
    public bool IsComment => Kind == KeyMacroCommandKind.Comment;

    /// <summary>
    /// Whether it is a command (remarks can be added)
    /// </summary>
    public bool IsCommand => !IsComment;

    /// <summary>
    /// Created from parsed results
    /// </summary>
    public static KeyMacroStepViewModel FromStep(KeyMacroStep step)
    {
        // The newly created object does not have subscribers yet, and attribute assignment will not trigger writeback.
        var vm = new KeyMacroStepViewModel
        {
            Kind = step.Kind,
            Text = step.Text,
            Note = step.Note ?? string.Empty
        };
        switch (step.Kind)
        {
            case KeyMacroCommandKind.KeyDown:
            case KeyMacroCommandKind.KeyUp:
            case KeyMacroCommandKind.KeyPress:
                vm.KeyName = KeyMacroKeys.GetName(step.Key);
                break;
            case KeyMacroCommandKind.MouseDown:
            case KeyMacroCommandKind.MouseUp:
                vm.Button = step.Button;
                break;
            case KeyMacroCommandKind.Click:
                vm.Button = step.Button;
                vm.HasPosition = step.HasPosition;
                if (step.HasPosition)
                {
                    vm.PositionX = step.X;
                    vm.PositionY = step.Y;
                }

                break;
            case KeyMacroCommandKind.MoveBy:
                vm.X = step.X;
                vm.Y = step.Y;
                break;
            case KeyMacroCommandKind.MoveTo:
                vm.PositionX = step.X;
                vm.PositionY = step.Y;
                break;
            case KeyMacroCommandKind.Scroll:
                vm.Amount = step.Amount;
                break;
            case KeyMacroCommandKind.Wait:
                vm.WaitMs = step.WaitMs;
                break;
        }

        return vm;
    }

    /// <summary>
    /// Create a new step of the specified type, with the parameters taking default values.
    /// </summary>
    public static KeyMacroStepViewModel Create(KeyMacroCommandKind kind)
    {
        return new KeyMacroStepViewModel { Kind = kind };
    }

    /// <summary>
    /// Make a copy
    /// </summary>
    public KeyMacroStepViewModel Clone()
    {
        return FromStep(ToStep());
    }

    /// <summary>
    /// Convert to an analytical model for writing back scripts. When parameters exceed the range, they will be processed as values ​​that can be written back to avoid writing scripts that cannot be parsed.
    /// </summary>
    public KeyMacroStep ToStep()
    {
        var key = KeyMacroKeys.TryParseKey(KeyName, out var vk) ? vk : User32.VK.VK_E;
        // Displacement is used for relative movement; game screen coordinates are used for absolute movement and click with coordinates, limited to 1920×1080
        var usePosition = Kind == KeyMacroCommandKind.MoveTo || (Kind == KeyMacroCommandKind.Click && HasPosition);
        return new KeyMacroStep
        {
            Kind = Kind,
            Key = key,
            Button = Button,
            X = usePosition ? Math.Clamp(PositionX, 0, KeyMacroParser.GameWidth) : X,
            Y = usePosition ? Math.Clamp(PositionY, 0, KeyMacroParser.GameHeight) : Y,
            HasPosition = Kind == KeyMacroCommandKind.Click && HasPosition,
            // The number of scroll wheel grids cannot be 0
            Amount = Amount == 0 ? 1 : Amount,
            WaitMs = Math.Clamp(WaitMs, 0, (int)(KeyMacroParser.MaxWaitSeconds * 1000)),
            // Comments and remarks cannot be wrapped, otherwise they will become multiple lines after being written back.
            Text = Text.ReplaceLineEndings(" "),
            Note = IsCommand && !string.IsNullOrWhiteSpace(Note) ? Note.ReplaceLineEndings(" ") : null
        };
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != null && !ViewOnlyProperties.Contains(e.PropertyName))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
