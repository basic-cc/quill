using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Quill.App.Home;

/// <summary>The header strip you drag a widget by. Shows the move cursor and keeps touch from scrolling the page.</summary>
public sealed class WidgetDragHandle : Grid
{
    public WidgetDragHandle()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // hit-testable everywhere, not just on the text
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        try { ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll); }
        catch { /* the cursor is a nicety */ }
    }
}

/// <summary>A card on the Home page: grip, icon and title in a header you can drag, a ⋯ menu, and a body.</summary>
public sealed class HomeWidget : Grid
{
    private readonly Border _bodyHost = new();
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

    public string Key { get; }
    public string Title { get; }
    public WidgetDragHandle DragHandle { get; } = new();

    /// <summary>Wired by the Home view: move earlier/later and reset the layout.</summary>
    public Action<int>? ShiftRequested { get; set; }
    public Func<int, bool>? CanShift { get; set; }
    public Action? ResetRequested { get; set; }

    public HomeWidget(string key, string title, string glyph)
    {
        Key = key;
        Title = title;
        CornerRadius = new CornerRadius(8);
        Background = Palette.Get("CardBackgroundFillColorDefaultBrush");
        BorderBrush = Palette.Get("CardStrokeColorDefaultBrush");
        BorderThickness = new Thickness(1);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AutomationProperties.SetName(this, title);

        DragHandle.Padding = new Thickness(14, 8, 8, 6);
        DragHandle.ColumnSpacing = 10;
        DragHandle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DragHandle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        DragHandle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DragHandle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DragHandle.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Palette.Get("AccentTextFillColorPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        var titleText = new TextBlock
        {
            Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            Foreground = Palette.TextPrimary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(titleText, 1);
        DragHandle.Children.Add(titleText);
        Grid.SetColumn(_actions, 2);
        DragHandle.Children.Add(_actions);

        var grip = new FontIcon { Glyph = "", FontSize = 14, Foreground = Palette.Get("GripFill"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        ToolTipService.SetToolTip(grip, "Drag to move");
        var more = SmallButton("", "More options");
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var earlier = Item(menu, "Move earlier", "", () => ShiftRequested?.Invoke(-1));
        var later = Item(menu, "Move later", "", () => ShiftRequested?.Invoke(1));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item(menu, "Reset layout", "", () => ResetRequested?.Invoke());
        menu.Opening += (_, _) =>
        {
            earlier.IsEnabled = CanShift?.Invoke(-1) ?? false;
            later.IsEnabled = CanShift?.Invoke(1) ?? false;
        };
        more.Flyout = menu;
        var tail = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { more, grip } };
        Grid.SetColumn(tail, 3);
        DragHandle.Children.Add(tail);
        Children.Add(DragHandle);

        _bodyHost.Padding = new Thickness(14, 2, 14, 14);
        Grid.SetRow(_bodyHost, 1);
        Children.Add(_bodyHost);

        // Keyboard: Ctrl+Shift+arrows move the focused widget.
        KeyDown += (_, e) =>
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrl || !shift) return;
            int delta = e.Key switch
            {
                Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Up => -1,
                Windows.System.VirtualKey.Right or Windows.System.VirtualKey.Down => 1,
                _ => 0,
            };
            if (delta == 0) return;
            ShiftRequested?.Invoke(delta);
            e.Handled = true;
        };
    }

    public UIElement? Body
    {
        get => _bodyHost.Child;
        set => _bodyHost.Child = value;
    }

    /// <summary>Adds a small icon button to the header, left of the ⋯ menu.</summary>
    public Button AddAction(string glyph, string tip, Action onClick)
    {
        var b = SmallButton(glyph, tip);
        b.Click += (_, _) => onClick();
        _actions.Children.Add(b);
        return b;
    }

    /// <summary>Picked up (true) or put down: an accent edge and slight transparency while it moves.</summary>
    public void SetLifted(bool lifted)
    {
        BorderBrush = Palette.Get(lifted ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush");
        Opacity = lifted ? 0.94 : 1;
    }

    private static Button SmallButton(string glyph, string tip)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 13 }, Padding = new Thickness(7, 5, 7, 5),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            Foreground = Palette.TextSecondary,
        };
        ToolTipService.SetToolTip(b, tip);
        AutomationProperties.SetName(b, tip);
        return b;
    }

    private static MenuFlyoutItem Item(MenuFlyout menu, string text, string glyph, Action action)
    {
        var it = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        it.Click += (_, _) => action();
        menu.Items.Add(it);
        return it;
    }
}
