using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Quill.App.Ink;

/// <summary>
/// Single-key shortcuts for the ink tools (Q pen, T shape, ...). They only fire while no text box has keyboard focus,
/// so typing a "q" into a note, the title or the search box never switches tools. The same table feeds the toolbar
/// tooltips, the "?" overlay and the settings page, so they can't drift apart.
/// </summary>
public static class ToolShortcuts
{
    public sealed record Shortcut(string Keys, string Description);

    public const string Pen = "Q", Highlighter = "H", Eraser = "E", Line = "L", Shape = "T", Select = "S", WriteOverText = "W";

    /// <summary>Single-key tool shortcuts, as shown to people.</summary>
    public static readonly Shortcut[] Tools =
    {
        new(Pen, "Pen"),
        new(Highlighter, "Highlighter"),
        new(Eraser, "Eraser"),
        new(Line, "Straight line"),
        new(Shape, "Shapes (press again to switch shape)"),
        new(Select, "Select (press again for lasso or rectangle)"),
        new("1  2  3", "Fine, medium or bold size for the current tool"),
        new(WriteOverText, "Write on top of text on or off"),
        new("?", "Show these shortcuts"),
    };

    /// <summary>The page's other shortcuts (these work with Ctrl, so some also work while typing).</summary>
    public static readonly Shortcut[] PageKeys =
    {
        new("Ctrl+Z", "Undo"),
        new("Ctrl+Y", "Redo"),
        new("Ctrl+C  Ctrl+X  Ctrl+V", "Copy, cut or paste the selection"),
        new("Delete", "Delete the selection"),
        new("Esc", "Clear the selection"),
        new("Ctrl+ +  Ctrl+ −", "Zoom in or out (or Ctrl + mouse wheel)"),
        new("Ctrl+0", "Reset zoom"),
    };

    /// <summary>Tooltip text with the shortcut appended, e.g. "Pen (Q)".</summary>
    public static string Tip(string tip, string key) => $"{tip}  ·  {key}";

    /// <summary>
    /// True when a single key press should be left alone: a text box, rich text box or password box has focus
    /// (that includes the inner boxes of search, number and combo boxes), or a dialog is open.
    /// </summary>
    public static bool IsTyping(XamlRoot? root)
    {
        if (root is null) return true;
        if (FocusManager.GetFocusedElement(root) is TextBox or RichEditBox or PasswordBox) return true;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
            if (popup.Child is ContentDialog) return true;
        return false;
    }

    /// <summary>A two-column list of shortcuts (keys on the left in a key-cap, description on the right).</summary>
    public static FrameworkElement List(IEnumerable<Shortcut> shortcuts)
    {
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var row = 0;
        foreach (var s in shortcuts)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var key = new Border
            {
                Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(4), MinWidth = 28,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Background = Palette.Get("SubtleFillColorSecondaryBrush"),
                BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = s.Keys, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center },
            };
            var text = new TextBlock { Text = s.Description, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(key, row); Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            grid.Children.Add(key);
            grid.Children.Add(text);
            row++;
        }
        return grid;
    }

    /// <summary>Both lists with headings, for the "?" overlay and the settings page.</summary>
    public static FrameworkElement Panel()
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 360 };
        panel.Children.Add(Heading("Tools (when you're not typing)"));
        panel.Children.Add(List(Tools));
        panel.Children.Add(Heading("Page"));
        panel.Children.Add(List(PageKeys));
        return panel;

        static TextBlock Heading(string text) => new()
        {
            Text = text, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(0, 6, 0, 2),
        };
    }

    /// <summary>The virtual keys for the size presets (top row and number pad).</summary>
    public static readonly (VirtualKey Key, int Index)[] SizeKeys =
    {
        (VirtualKey.Number1, 0), (VirtualKey.Number2, 1), (VirtualKey.Number3, 2),
        (VirtualKey.NumberPad1, 0), (VirtualKey.NumberPad2, 1), (VirtualKey.NumberPad3, 2),
    };
}
