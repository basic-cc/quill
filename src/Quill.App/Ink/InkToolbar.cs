using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.App.Ink;

/// <summary>
/// The ink toolbar: undo, redo | pen (style menu), highlighter, eraser, straight line, shapes, lasso |
/// colour presets + custom colour | move/pan, paste, more.
/// Tapping an already selected tool opens its options.
/// </summary>
public sealed class InkToolbar : UserControl
{
    private readonly InkToolState _state;
    private readonly UndoStack _undo;
    private readonly Dictionary<InkTool, ToggleButton> _toolButtons = new();
    private readonly StackPanel _colors = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _undoButton;
    private readonly Button _redoButton;
    private readonly FontIcon _shapeIcon = new() { Glyph = "", FontSize = 16 };
    private bool _syncing;

    public event Action? PasteRequested;

    public InkToolbar(InkToolState state, UndoStack undo, MenuFlyout moreMenu)
    {
        _state = state;
        _undo = undo;

        HorizontalAlignment = HorizontalAlignment.Center;
        var frame = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 4, 6, 4),
            Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
        };
        Content = frame;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        frame.Child = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
        };

        _undoButton = IconButton("", "Undo ink (Ctrl+Z)", (_, _) => _undo.Undo());
        _redoButton = IconButton("", "Redo ink (Ctrl+Y)", (_, _) => _undo.Redo());
        row.Children.Add(_undoButton);
        row.Children.Add(_redoButton);
        row.Children.Add(Separator());

        row.Children.Add(ToolButton(InkTool.Pen, new FontIcon { Glyph = "", FontSize = 16 }, "Pen (tap again for style)", PenFlyout()));
        row.Children.Add(ToolButton(InkTool.Highlighter, new FontIcon { Glyph = "", FontSize = 16 }, "Highlighter", HighlighterFlyout()));
        row.Children.Add(ToolButton(InkTool.Eraser, new FontIcon { Glyph = "", FontSize = 16 }, "Eraser (or flip the pen)", null));
        var lineIcon = new Line { X1 = 2, Y1 = 16, X2 = 16, Y2 = 2, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 18, Height = 18 };
        lineIcon.Stroke = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        row.Children.Add(ToolButton(InkTool.Line, lineIcon, "Straight line", null));
        row.Children.Add(ToolButton(InkTool.Shape, _shapeIcon, "Shapes (tap again to pick)", ShapeFlyout()));
        row.Children.Add(ToolButton(InkTool.Lasso, new FontIcon { Glyph = "", FontSize = 16 }, "Lasso select (or hold the pen button)", null));
        row.Children.Add(Separator());

        row.Children.Add(_colors);
        row.Children.Add(Separator());

        row.Children.Add(ToolButton(InkTool.Pan, new FontIcon { Glyph = "", FontSize = 16 }, "Move: pen scrolls the page", null));
        row.Children.Add(IconButton("", "Paste", (_, _) => PasteRequested?.Invoke()));
        var more = IconButton("", "More", null);
        more.Flyout = moreMenu;
        row.Children.Add(more);

        _state.Changed += Sync;
        _undo.Changed += Sync;
        Sync();
    }

    private void Sync()
    {
        _syncing = true;
        foreach (var (tool, btn) in _toolButtons) btn.IsChecked = _state.Tool == tool;
        _undoButton.IsEnabled = _undo.CanUndo;
        _redoButton.IsEnabled = _undo.CanRedo;
        _shapeIcon.Glyph = _state.Shape switch
        {
            ShapeKind.Ellipse => "",
            ShapeKind.Triangle => "",
            ShapeKind.Arrow => "",
            _ => "",
        };
        BuildColors();
        _syncing = false;
    }

    private void BuildColors()
    {
        _colors.Children.Clear();
        var presets = _state.Tool == InkTool.Highlighter ? InkToolState.HighlighterPresets : InkToolState.PenPresets;
        var active = _state.ActiveColor;
        foreach (var c in presets) _colors.Children.Add(ColorSwatch(c, active == c));

        var isCustom = !presets.Contains(active);
        var custom = new Button
        {
            Width = 30, Height = 30, Padding = new Thickness(0), CornerRadius = new CornerRadius(15),
            Background = isCustom ? new SolidColorBrush(InkRenderer.ToColor(active)) : new SolidColorBrush(Colors.Transparent),
            BorderBrush = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 240, 140, 30)),
            BorderThickness = new Thickness(2),
            Content = new FontIcon { Glyph = "", FontSize = 12 },
        };
        ToolTipService.SetToolTip(custom, "Custom colour");
        var picker = new ColorPicker
        {
            Color = InkRenderer.ToColor(active),
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
        };
        var done = new Button { Content = "Use colour", HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var flyout = new Flyout { Content = new StackPanel { Spacing = 8, Children = { picker, done } } };
        done.Click += (_, _) =>
        {
            var col = picker.Color;
            _state.SetColor(Core.Export.InkColors.Join(255, col.R, col.G, col.B));
            flyout.Hide();
        };
        custom.Flyout = flyout;
        _colors.Children.Add(custom);
    }

    private Button ColorSwatch(uint argb, bool selected)
    {
        var ring = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(selected ? 2 : 0),
            BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            Padding = new Thickness(selected ? 3 : 2),
            Child = new Ellipse { Fill = new SolidColorBrush(InkRenderer.ToColor(argb)) },
        };
        var b = new Button
        {
            Content = ring, Padding = new Thickness(0), Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(15),
        };
        b.Click += (_, _) => _state.SetColor(argb);
        return b;
    }

    private ToggleButton ToolButton(InkTool tool, UIElement icon, string tip, FlyoutBase? options)
    {
        var b = new ToggleButton
        {
            Content = icon, Width = 40, Height = 36, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) =>
        {
            if (_syncing) return;
            var wasActive = _state.Tool == tool;
            if (tool == InkTool.Pan && wasActive) _state.SetTool(InkTool.Pen);
            else _state.SetTool(tool);
            if (wasActive && options is not null) options.ShowAt(b);
            Sync();
        };
        _toolButtons[tool] = b;
        return b;
    }

    private static Button IconButton(string glyph, string tip, RoutedEventHandler? click)
    {
        var b = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 16 }, Width = 40, Height = 36, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(b, tip);
        if (click is not null) b.Click += click;
        return b;
    }

    private static UIElement Separator() => new Border
    {
        Width = 1, Margin = new Thickness(6, 6, 6, 6),
        Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
    };

    private Flyout PenFlyout()
    {
        var panel = new StackPanel { Spacing = 8, Width = 220 };
        panel.Children.Add(new TextBlock { Text = "Pen style", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var styles = new RadioButtons();
        styles.Items.Add("Ballpoint");
        styles.Items.Add("Fountain pen (pressure)");
        styles.Items.Add("Pencil");
        styles.SelectedIndex = _state.PenStyle switch { StrokeTool.Fountain => 1, StrokeTool.Pencil => 2, _ => 0 };
        styles.SelectionChanged += (_, _) => _state.SetPenStyle(styles.SelectedIndex switch { 1 => StrokeTool.Fountain, 2 => StrokeTool.Pencil, _ => StrokeTool.Pen });
        panel.Children.Add(styles);
        panel.Children.Add(new TextBlock { Text = "Thickness", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var slider = new Slider { Minimum = 0.5, Maximum = 10, StepFrequency = 0.5, Value = _state.PenWidth };
        slider.ValueChanged += (_, e) => _state.SetPenWidth((float)e.NewValue);
        panel.Children.Add(slider);
        return new Flyout { Content = panel };
    }

    private Flyout HighlighterFlyout()
    {
        var panel = new StackPanel { Spacing = 8, Width = 220 };
        panel.Children.Add(new TextBlock { Text = "Highlighter thickness", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        var slider = new Slider { Minimum = 4, Maximum = 40, StepFrequency = 1, Value = _state.HighlighterWidth };
        slider.ValueChanged += (_, e) => _state.SetHighlighterWidth((float)e.NewValue);
        panel.Children.Add(slider);
        return new Flyout { Content = panel };
    }

    private MenuFlyout ShapeFlyout()
    {
        var menu = new MenuFlyout();
        void Add(string text, string glyph, ShapeKind kind)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => _state.SetShape(kind);
            menu.Items.Add(item);
        }
        Add("Rectangle", "", ShapeKind.Rectangle);
        Add("Ellipse", "", ShapeKind.Ellipse);
        Add("Triangle", "", ShapeKind.Triangle);
        Add("Arrow", "", ShapeKind.Arrow);
        return menu;
    }
}
