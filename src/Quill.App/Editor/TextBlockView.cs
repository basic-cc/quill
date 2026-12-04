using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Quill.Core.Model;
using Windows.System;
using Windows.UI.Core;

namespace Quill.App.Editor;

public interface IBlockView
{
    Block Block { get; }
    FrameworkElement Element { get; }
}

/// <summary>What block views need from the page editor.</summary>
public interface IBlockHost
{
    void BlockChanged(Block block);
    void SplitBlock(TextBlockView view, string before, string after);
    void MergeWithPrevious(TextBlockView view);
    void FocusNeighbour(IBlockView view, int direction, bool caretAtEnd);
    void ChangeType(TextBlockView view, BlockType type);
    void DeleteBlock(IBlockView view);
    void InsertBlockAfter(IBlockView view, Block block, bool focus);
    void BlockFocused(IBlockView view);
    void ShowBlockMenu(IBlockView view, FrameworkElement anchor);
}

/// <summary>
/// A paragraph, heading, list item, checklist item, quote or code block. Typing Markdown at the start of a block
/// changes its type ("# ", "- ", "1. ", "[] ", "> ", "```", "---").
/// </summary>
public sealed class TextBlockView : Grid, IBlockView
{
    private readonly IBlockHost _host;
    private readonly TextBox _box;
    private readonly ContentPresenter _gutter = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border _quoteBar;
    private readonly Button _handle;
    private bool _updating;

    public Block Block { get; }
    public FrameworkElement Element => this;
    public TextBox TextBox => _box;

    public TextBlockView(Block block, IBlockHost host)
    {
        Block = block;
        _host = host;

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });   // drag/menu handle
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });       // indent + bullet/checkbox
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _handle = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 },
            Padding = new Thickness(2), Width = 24, Height = 24, Opacity = 0,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(_handle, "Block options");
        _handle.Click += (_, _) => _host.ShowBlockMenu(this, _handle);
        PointerEntered += (_, _) => _handle.Opacity = 0.7;
        PointerExited += (_, _) => _handle.Opacity = 0;
        Children.Add(_handle);

        Children.Add(_gutter);
        SetColumn(_gutter, 1);

        _quoteBar = new Border
        {
            Width = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed,
            Background = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"],
        };
        Children.Add(_quoteBar);
        SetColumn(_quoteBar, 2);

        _box = new TextBox
        {
            Text = block.Text,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 4, 4, 4),
            MinHeight = 0,
            IsSpellCheckEnabled = true,
        };
        Children.Add(_box);
        SetColumn(_box, 2);

        _box.TextChanged += OnTextChanged;
        _box.PreviewKeyDown += OnPreviewKeyDown;
        _box.GotFocus += (_, _) => _host.BlockFocused(this);

        ApplyStyle();
    }

    public void ApplyStyle(int listNumber = 0)
    {
        var b = Block;
        double size = 15;
        var weight = FontWeights.Normal;
        double top = 0;
        switch (b.Type)
        {
            case BlockType.Heading1: size = 28; weight = FontWeights.SemiBold; top = 14; break;
            case BlockType.Heading2: size = 22; weight = FontWeights.SemiBold; top = 10; break;
            case BlockType.Heading3: size = 18; weight = FontWeights.SemiBold; top = 6; break;
        }
        _box.FontSize = size;
        _box.FontWeight = weight;
        _box.FontStyle = b.Type == BlockType.Quote ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
        _box.FontFamily = b.Type == BlockType.Code ? new FontFamily("Cascadia Mono, Consolas") : new FontFamily("Segoe UI Variable Text, Segoe UI");
        _box.Background = b.Type == BlockType.Code
            ? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"]
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _box.Margin = new Thickness(b.Type == BlockType.Quote ? 12 : 0, 0, 0, 0);
        _box.PlaceholderText = b.Type switch
        {
            BlockType.Heading1 => "Heading 1",
            BlockType.Heading2 => "Heading 2",
            BlockType.Heading3 => "Heading 3",
            BlockType.Checklist => "To-do",
            BlockType.Bullet or BlockType.Numbered => "List",
            BlockType.Code => "Code",
            _ => "",
        };
        _box.Opacity = b.Type == BlockType.Checklist && b.Checked ? 0.55 : 1;
        _quoteBar.Visibility = b.Type == BlockType.Quote ? Visibility.Visible : Visibility.Collapsed;
        Margin = new Thickness(0, top, 0, 0);

        var indent = b.IsList ? b.Indent * 24.0 : 0;
        _gutter.Margin = new Thickness(indent, 0, 0, 0);
        _gutter.Content = b.Type switch
        {
            BlockType.Bullet => Marker((b.Indent % 3) switch { 0 => "•", 1 => "◦", _ => "▪" }, size),
            BlockType.Numbered => Marker(listNumber + ".", size),
            BlockType.Checklist => CheckBoxFor(b),
            _ => null,
        };
    }

    private static TextBlock Marker(string text, double size) => new()
    {
        Text = text, FontSize = size, MinWidth = 22, TextAlignment = TextAlignment.Right,
        Margin = new Thickness(0, 4, 4, 0), Opacity = 0.8,
    };

    private CheckBox CheckBoxFor(Block b)
    {
        var cb = new CheckBox { IsChecked = b.Checked, MinWidth = 0, Margin = new Thickness(0, 0, 0, 0), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
        cb.Checked += (_, _) => SetChecked(true);
        cb.Unchecked += (_, _) => SetChecked(false);
        return cb;
    }

    private void SetChecked(bool value)
    {
        if (Block.Checked == value) return;
        Block.Checked = value;
        _box.Opacity = value ? 0.55 : 1;
        _host.BlockChanged(Block);
    }

    public void FocusText(bool caretAtEnd = true, int? caret = null)
    {
        _box.Focus(FocusState.Programmatic);
        var pos = caret ?? (caretAtEnd ? _box.Text.Length : 0);
        _box.Select(Math.Clamp(pos, 0, _box.Text.Length), 0);
    }

    public void SetText(string text)
    {
        _updating = true;
        _box.Text = text;
        Block.Text = text;
        _updating = false;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        var text = _box.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        Block.Text = text;

        // Markdown-style shortcuts typed at the very start of a paragraph.
        if (Block.Type is BlockType.Paragraph or BlockType.Bullet or BlockType.Numbered && _box.SelectionStart <= 5)
        {
            (string Prefix, BlockType Type)[] rules =
            {
                ("### ", BlockType.Heading3), ("## ", BlockType.Heading2), ("# ", BlockType.Heading1),
                ("[] ", BlockType.Checklist), ("[ ] ", BlockType.Checklist), ("- [ ] ", BlockType.Checklist),
                ("- ", BlockType.Bullet), ("* ", BlockType.Bullet), ("1. ", BlockType.Numbered), ("> ", BlockType.Quote),
            };
            foreach (var (prefix, type) in rules)
            {
                if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (Block.Type == type) break;
                if (Block.Type != BlockType.Paragraph && !(type == BlockType.Checklist && Block.Type == BlockType.Bullet)) break;
                SetText(text[prefix.Length..]);
                _host.ChangeType(this, type);
                FocusText(false);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "```")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Code);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "---")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Divider);
                return;
            }
        }
        _host.BlockChanged(Block);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = IsDown(VirtualKey.Shift);
        var ctrl = IsDown(VirtualKey.Control);
        var alt = IsDown(VirtualKey.Menu);
        var caret = _box.SelectionStart;
        var text = _box.Text;

        switch (e.Key)
        {
            case VirtualKey.Enter when ctrl && Block.Type == BlockType.Checklist:
                SetChecked(!Block.Checked);
                ApplyStyle();
                e.Handled = true;
                break;

            case VirtualKey.Enter when !shift || Block.Type is BlockType.Heading1 or BlockType.Heading2 or BlockType.Heading3:
                if (Block.Type == BlockType.Code && !ctrl) return; // Enter = newline inside code; Ctrl+Enter leaves it.
                if (Block.IsList && text.Length == 0)
                {
                    // Enter on an empty list item ends the list.
                    if (Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                    else _host.ChangeType(this, BlockType.Paragraph);
                    e.Handled = true;
                    return;
                }
                var end = caret + _box.SelectionLength;
                _host.SplitBlock(this, text[..Math.Min(caret, text.Length)], text[Math.Min(end, text.Length)..]);
                e.Handled = true;
                break;

            case VirtualKey.Back when caret == 0 && _box.SelectionLength == 0:
                if (Block.IsList && Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                else if (Block.Type != BlockType.Paragraph) _host.ChangeType(this, BlockType.Paragraph);
                else _host.MergeWithPrevious(this);
                e.Handled = true;
                break;

            case VirtualKey.Delete when caret == text.Length && _box.SelectionLength == 0 && text.Length == 0:
                _host.DeleteBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Tab when Block.IsList:
                Block.Indent = Math.Clamp(Block.Indent + (shift ? -1 : 1), 0, 6);
                _host.ChangeType(this, Block.Type);
                e.Handled = true;
                break;

            case VirtualKey.Up when !shift && IsOnFirstLine():
                _host.FocusNeighbour(this, -1, true);
                e.Handled = true;
                break;

            case VirtualKey.Down when !shift && IsOnLastLine():
                _host.FocusNeighbour(this, 1, false);
                e.Handled = true;
                break;

            case VirtualKey.Number1 when ctrl && alt: _host.ChangeType(this, BlockType.Heading1); e.Handled = true; break;
            case VirtualKey.Number2 when ctrl && alt: _host.ChangeType(this, BlockType.Heading2); e.Handled = true; break;
            case VirtualKey.Number3 when ctrl && alt: _host.ChangeType(this, BlockType.Heading3); e.Handled = true; break;
            case VirtualKey.Number0 when ctrl && alt: _host.ChangeType(this, BlockType.Paragraph); e.Handled = true; break;
            case VirtualKey.Number8 when ctrl && shift: _host.ChangeType(this, BlockType.Bullet); e.Handled = true; break;
            case VirtualKey.Number7 when ctrl && shift: _host.ChangeType(this, BlockType.Numbered); e.Handled = true; break;
            case VirtualKey.Number9 when ctrl && shift: _host.ChangeType(this, BlockType.Checklist); e.Handled = true; break;
        }
    }

    private bool IsOnFirstLine()
    {
        if (_box.Text.Length == 0 || _box.SelectionStart == 0) return true;
        try
        {
            var first = _box.GetRectFromCharacterIndex(0, false);
            var here = _box.GetRectFromCharacterIndex(Math.Min(_box.SelectionStart, _box.Text.Length - 1), _box.SelectionStart >= _box.Text.Length);
            return here.Top <= first.Top + 2;
        }
        catch { return false; }
    }

    private bool IsOnLastLine()
    {
        var len = _box.Text.Length;
        if (len == 0 || _box.SelectionStart >= len) return true;
        try
        {
            var last = _box.GetRectFromCharacterIndex(len - 1, true);
            var here = _box.GetRectFromCharacterIndex(_box.SelectionStart, false);
            return here.Top >= last.Top - 2;
        }
        catch { return false; }
    }
}
