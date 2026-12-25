using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Quill.App.Controls;

/// <summary>
/// The settings page (gear button in the sidebar). Sections are registered with <see cref="Register"/>, so any part of
/// the app can add its own toggles:
/// <code>
/// SettingsView.Register("Pen", 20, () => SettingsView.Toggle("Write over text", get, set));
/// </code>
/// Each section's builder runs every time the page opens, so it always shows current values.
/// </summary>
public sealed class SettingsView : Grid
{
    private sealed record SectionDef(string Title, int Order, Func<FrameworkElement> Build);

    private static readonly List<SectionDef> Sections = new();
    private readonly StackPanel _panel = new() { Spacing = 4, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(32, 4, 32, 40) };

    public event Action? CloseRequested;

    /// <summary>Adds a section to the settings page. Lower <paramref name="order"/> comes first.</summary>
    public static void Register(string title, int order, Func<FrameworkElement> build)
    {
        Sections.RemoveAll(s => s.Title == title);
        Sections.Add(new SectionDef(title, order, build));
    }

    public SettingsView()
    {
        Background = Palette.Get("LayerFillColorDefaultBrush");
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var back = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 14 }, Padding = new Thickness(8, 6, 8, 6),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(back, "Back to your notes");
        back.Click += (_, _) => CloseRequested?.Invoke();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Padding = new Thickness(24, 16, 24, 8) };
        header.Children.Add(back);
        header.Children.Add(new TextBlock { Text = "Settings", Style = (Style)Application.Current.Resources["TitleTextBlockStyle"], VerticalAlignment = VerticalAlignment.Center });
        Children.Add(header);

        var scroll = new ScrollViewer { Content = _panel };
        SetRow(scroll, 1);
        Children.Add(scroll);
    }

    /// <summary>Rebuilds every section from current values.</summary>
    public void Refresh()
    {
        _panel.Children.Clear();
        foreach (var s in Sections.OrderBy(s => s.Order))
        {
            _panel.Children.Add(new TextBlock
            {
                Text = s.Title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new Thickness(2, 20, 0, 6),
            });
            FrameworkElement content;
            try { content = s.Build(); }
            catch (Exception ex) { content = new TextBlock { Text = "Couldn't show these settings: " + ex.Message, Foreground = Palette.TextSecondary }; }
            _panel.Children.Add(content);
        }
    }

    // ------------------------------------------------------------------ building blocks for sections

    /// <summary>A settings card: title and description on the left, a control on the right.</summary>
    public static FrameworkElement Card(string title, string? description, FrameworkElement? control, string? glyph = null)
    {
        var grid = new Grid
        {
            Padding = new Thickness(16, 12, 16, 12), ColumnSpacing = 14, MinHeight = 64, CornerRadius = new CornerRadius(6),
            Background = Palette.Get("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 3),
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (glyph is not null)
            grid.Children.Add(new FontIcon { Glyph = glyph, FontSize = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(description))
            text.Children.Add(new TextBlock
            {
                Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = Palette.Get("TextFillColorSecondaryBrush"),
            });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 2);
            grid.Children.Add(control);
        }
        return grid;
    }

    /// <summary>A card with an on/off switch.</summary>
    public static FrameworkElement Toggle(string title, string? description, Func<bool> get, Action<bool> set, string? glyph = null)
    {
        var sw = new ToggleSwitch { IsOn = get(), OnContent = "On", OffContent = "Off", MinWidth = 0 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(sw, title);
        sw.Toggled += (_, _) => set(sw.IsOn);
        return Card(title, description, sw, glyph);
    }

    /// <summary>A card with a drop-down of choices.</summary>
    public static FrameworkElement Choice(string title, string? description, IReadOnlyList<string> options, Func<int> get, Action<int> set, string? glyph = null)
    {
        var box = new ComboBox { ItemsSource = options.ToList(), SelectedIndex = Math.Clamp(get(), 0, options.Count - 1), MinWidth = 180 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, title);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(box.SelectedIndex); };
        return Card(title, description, box, glyph);
    }

    /// <summary>A card with a button.</summary>
    public static FrameworkElement ActionCard(string title, string? description, string buttonText, Action onClick, string? glyph = null)
    {
        var b = new Button { Content = buttonText };
        b.Click += (_, _) => onClick();
        return Card(title, description, b, glyph);
    }

    /// <summary>Stacks several cards into one section.</summary>
    public static FrameworkElement Group(params FrameworkElement[] cards)
    {
        var panel = new StackPanel();
        foreach (var c in cards) panel.Children.Add(c);
        return panel;
    }
}
