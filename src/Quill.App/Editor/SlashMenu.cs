using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Quill.Core.Commands;
using Windows.Foundation;

namespace Quill.App.Editor;

/// <summary>
/// The Notion-style "/" menu: a small popup under the caret listing <see cref="SlashCommands"/> filtered by what
/// you type after the slash. It never takes keyboard focus, so typing keeps going into the text box; the owning
/// text block forwards Up / Down / Enter / Tab / Escape.
/// </summary>
public sealed class SlashMenu
{
    private const double MenuWidth = 300;
    private const double MenuMaxHeight = 340;

    private readonly Popup _popup;
    private readonly Border _card;
    private readonly StackPanel _list;
    private readonly ScrollViewer _scroll;
    private IReadOnlyList<SlashCommand> _items = Array.Empty<SlashCommand>();
    private readonly List<Button> _buttons = new();
    private int _selected;

    public event Action<SlashCommand>? Chosen;

    public bool IsOpen => _popup.IsOpen;

    public SlashMenu()
    {
        _list = new StackPanel { Padding = new Thickness(4) };
        _scroll = new ScrollViewer
        {
            Content = _list,
            MaxHeight = MenuMaxHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowFocusOnInteraction = false,
        };
        _card = new Border
        {
            Width = MenuWidth,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
            Background = (Brush)Application.Current.Resources["AcrylicInAppFillColorDefaultBrush"],
            Child = _scroll,
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 32),
        };
        _popup = new Popup { Child = _card, IsLightDismissEnabled = false, ShouldConstrainToRootBounds = true };
    }

    /// <summary>Shows (or updates) the menu for <paramref name="query"/>, anchored under character <paramref name="anchorIndex"/> of <paramref name="box"/>.</summary>
    /// <returns>False (and the menu closes) when nothing matches.</returns>
    public bool Show(TextBox box, int anchorIndex, string query)
    {
        var items = SlashCommands.Filter(query);
        if (items.Count == 0 || box.XamlRoot is null)
        {
            Close();
            return false;
        }
        if (!ReferenceEquals(items, _items) && !items.SequenceEqual(_items)) Populate(items);
        _card.RequestedTheme = box.ActualTheme;

        if (!_popup.IsOpen) Position(box, anchorIndex);
        _popup.IsOpen = true;
        return true;
    }

    private void Position(TextBox box, int anchorIndex)
    {
        _popup.XamlRoot = box.XamlRoot;
        Rect caret;
        try { caret = box.GetRectFromCharacterIndex(Math.Clamp(anchorIndex, 0, Math.Max(0, box.Text.Length - 1)), anchorIndex >= box.Text.Length); }
        catch { caret = new Rect(0, 0, 0, box.ActualHeight); }
        var t = box.TransformToVisual(null);
        var below = t.TransformPoint(new Point(caret.Left, caret.Bottom + 4));
        var above = t.TransformPoint(new Point(caret.Left, caret.Top - 4));
        var root = box.XamlRoot.Size;
        var height = Math.Min(MenuMaxHeight + 10, 12 + _items.Count * 48);
        var y = below.Y + height > root.Height && above.Y - height > 0 ? above.Y - height : below.Y;
        var x = Math.Clamp(below.X, 4, Math.Max(4, root.Width - MenuWidth - 8));
        _popup.HorizontalOffset = x;
        _popup.VerticalOffset = y;
    }

    private void Populate(IReadOnlyList<SlashCommand> items)
    {
        _items = items;
        _list.Children.Clear();
        _buttons.Clear();
        foreach (var cmd in items)
        {
            var icon = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 10, 0),
                BorderThickness = new Thickness(1),
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                Child = new FontIcon { Glyph = cmd.Glyph, FontSize = 16 },
            };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = cmd.Title, FontSize = 14 });
            text.Children.Add(new TextBlock { Text = cmd.Description, FontSize = 12, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } };
            var button = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 4, 6, 4),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(5),
                AllowFocusOnInteraction = false,
                IsTabStop = false,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            var chosen = cmd;
            button.Click += (_, _) => Choose(chosen);
            button.PointerEntered += (_, _) => Select(_buttons.IndexOf(button), bringIntoView: false);
            _buttons.Add(button);
            _list.Children.Add(button);
        }
        Select(0);
    }

    private void Select(int index, bool bringIntoView = true)
    {
        if (_buttons.Count == 0) return;
        _selected = (index % _buttons.Count + _buttons.Count) % _buttons.Count;
        for (int i = 0; i < _buttons.Count; i++)
            _buttons[i].Background = i == _selected
                ? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (bringIntoView) _buttons[_selected].StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    public void MoveSelection(int delta) => Select(_selected + delta);

    public void CommitSelection()
    {
        if (_selected >= 0 && _selected < _items.Count) Choose(_items[_selected]);
    }

    private void Choose(SlashCommand cmd)
    {
        Close();
        Chosen?.Invoke(cmd);
    }

    public void Close()
    {
        if (_popup.IsOpen) _popup.IsOpen = false;
        _items = Array.Empty<SlashCommand>();
    }
}
