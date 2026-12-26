using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Quill.Core.Commands;
using Quill.Core.Equations;
using Quill.Core.Model;
using Quill.Core.Text;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;
using TextSpan = Quill.Core.Text.TextSpan;

namespace Quill.App.Editor;

public interface IBlockView
{
    Block Block { get; }
    FrameworkElement Element { get; }
    /// <summary>The grip beside the block: drag to move it, click for its menu.</summary>
    BlockHandle Handle { get; }
}

/// <summary>What block views need from the page editor.</summary>
public interface IBlockHost
{
    void BlockChanged(Block block);
    /// <summary>Splits the block at the caret: text before <paramref name="caret"/> stays, text after <paramref name="selectionEnd"/> moves to a new block.</summary>
    void SplitBlock(TextBlockView view, int caret, int selectionEnd);
    void MergeWithPrevious(TextBlockView view);
    void FocusNeighbour(IBlockView view, int direction, bool caretAtEnd);
    void ChangeType(TextBlockView view, BlockType type);
    void DeleteBlock(IBlockView view);
    void InsertBlockAfter(IBlockView view, Block block, bool focus);
    void BlockFocused(IBlockView view);
    void ShowBlockMenu(IBlockView view, FrameworkElement anchor);
    /// <summary>A block's grip started dragging (mouse or touch; the editor handles the pen itself).</summary>
    void BeginBlockDrag(IBlockView view);
    void ContinueBlockDrag(PointerRoutedEventArgs e);
    /// <summary>Drops the dragged block at the marked spot.</summary>
    void EndBlockDrag();
    /// <summary>The corner button of a PDF page being resized was pressed, dragged and let go (mouse or touch).</summary>
    void BeginPageSizeDrag(PointerRoutedEventArgs e);
    void ContinuePageSizeDrag(PointerRoutedEventArgs e);
    void EndPageSizeDrag();
    /// <summary>Runs a block-level "/" command (turn into, divider, drawing area). The "/query" text is already removed.</summary>
    void ApplySlashCommand(TextBlockView view, SlashCommand command);
    /// <summary>Moves the caret to the start of the next text block, adding a paragraph if there isn't one.</summary>
    void LeaveBlock(TextBlockView view);
    /// <summary>The selection or the formatting under the caret changed (the formatting bar shows it).</summary>
    void FormatChanged(TextBlockView view);
    /// <summary>Ctrl+K: open the link editor for the selection.</summary>
    void EditLinkRequested(TextBlockView view);
    /// <summary>A mouse or pen press in the block's text: a drag from here can select on into other blocks.</summary>
    void TextPointerPressed(TextBlockView view, PointerRoutedEventArgs e);
    /// <summary>
    /// A key in a text block, before the block acts on it, so text selected across blocks can be copied, deleted
    /// or typed over (and Ctrl+A can select every block). True when the key is used up.
    /// </summary>
    bool TextSelectionKey(TextBlockView view, VirtualKey key, bool ctrl, bool shift, bool alt);
    /// <summary>Ctrl+Z with nothing left in the block's own undo: brings back blocks joined by deleting a selection across them.</summary>
    bool UndoTextJoin(TextBlockView view);
    /// <summary>The block's text right after a deletion across blocks joined it, while that can still be undone; otherwise null.</summary>
    string? JoinedText(TextBlockView view);
}

/// <summary>What the formatting bar shows for the focused text block.</summary>
public sealed record FormatState(
    BlockType Type, bool Rich, bool Bold, bool Italic, bool Underline, double? Size,
    string? Link, TextAlign Align, double LineSpacing, bool HasSelection);

/// <summary>
/// A text block (paragraph, heading, list, checklist, quote, code or math). Markdown shortcuts at the start change
/// its type and "/" opens the command menu. Formatting is edited in a RichEditBox and read back into
/// <see cref="Block.Spans"/>. Math blocks show LaTeX with a live preview while editing, otherwise the equation.
/// </summary>
public sealed class TextBlockView : Grid, IBlockView
{
    private const int BoldWeight = 700;
    public static int Live; // TEMPORARY
    ~TextBlockView() => Interlocked.Decrement(ref Live);
    private static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private readonly IBlockHost _host;
    private readonly RichEditBox _box;
    private readonly ContentPresenter _gutter = new() { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border _quoteBar;
    private readonly BlockHandle _handle;
    private readonly StackPanel _content;
    private readonly SmoothCaret _caret;
    private bool _updating;
    /// <summary>A size picked with nothing selected: what is typed next at <see cref="_typedSizeAt"/> takes it (null: the style's size).</summary>
    private bool _hasTypedSize;
    private double? _typedSize;
    private int _typedSizeAt;
    /// <summary>Set by undo/redo: the editor changed sizes itself, so the next sync reads them back (once).</summary>
    private bool _sizesFromEditor;

    // Rich text state
    private string _lastText = "";
    private bool _pasting;
    private List<TextSpan> _links = new();
    private (BlockType Type, ElementTheme Theme)? _formatKey;

    // "/" menu
    private SlashMenu? _slash;
    private int _slashIndex = -1;
    private int _dismissedSlash = -1;

    // Math preview
    private Border? _mathPanel;
    private Image? _mathImage;
    private DispatcherQueueTimer? _mathTimer;
    private string? _renderedLatex;
    private ElementTheme _renderedTheme;

    public Block Block { get; }
    public FrameworkElement Element => this;
    public BlockHandle Handle => _handle;
    public RichEditBox Editor => _box;
    private RichEditTextDocument Doc => _box.Document;

    public TextBlockView(Block block, IBlockHost host)
    {
        Block = block;
        _host = host;
        Interlocked.Increment(ref Live);
        if (block.Text.Contains('\r')) block.Text = block.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        block.Spans = RichText.Normalize(block.Spans, block.Text.Length);

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });   // drag/menu handle
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });       // indent + bullet/checkbox
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _handle = new BlockHandle(this, host) { Margin = new Thickness(2, 6, 0, 0) };
        PointerEntered += (_, _) => _handle.SetPointerOver(true);
        PointerExited += (_, _) => _handle.SetPointerOver(false);
        Children.Add(_handle);

        Children.Add(_gutter);
        SetColumn(_gutter, 1);

        _quoteBar = new Border
        {
            Width = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed,
            Background = Palette.Get("ControlStrongStrokeColorDefaultBrush"),
        };
        Children.Add(_quoteBar);
        SetColumn(_quoteBar, 2);

        _box = new RichEditBox
        {
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 4, 4, 4),
            MinHeight = 0,
            IsSpellCheckEnabled = true,
        };
        // Lets the UI stress tests (tests/Quill.StressTests) find the page's text blocks; screen readers don't show it.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_box, "TextBlock");
        // Quill draws the caret itself, on a layer over the editor (see SmoothCaret).
        _caret = new SmoothCaret(_box, () => Block.IsRich ? CurrentFontSize * 96 / 72 : CurrentFontSize); // in pixels
        var editorHost = new Grid { Children = { _box, _caret.Layer } };
        _content = new StackPanel { Children = { editorHost } };
        Children.Add(_content);
        SetColumn(_content, 2);

        _box.TextChanged += OnTextChanged;
        _box.PreviewKeyDown += OnPreviewKeyDown;
        _box.Paste += OnPaste;
        _box.GotFocus += (_, _) =>
        {
            RestoreHighlight();
            _box.SelectionChanged -= OnSelectionChanged;
            _box.SelectionChanged += OnSelectionChanged;
            _handle.SetFocused(true);
            _host.BlockFocused(this);
            _host.FormatChanged(this);
            if (Block.Type == BlockType.Math) UpdateMathLayout();
        };
        _box.LostFocus += (_, _) =>
        {
            _box.SelectionChanged -= OnSelectionChanged;
            _handle.SetFocused(false);
            CloseSlashMenu();
            if (Block.Type == BlockType.Math) UpdateMathLayout();
        };
        _box.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => _host.TextPointerPressed(this, e)), true);
        // Ctrl+click opens a link.
        _box.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control) || SelectionLength > 0) return;
            if (LinkAt(SelectionStart) is { } link) _ = OpenLinkAsync(link.Style.Link!);
        }), true);
        ActualThemeChanged += (_, _) =>
        {
            RestoreHighlight();
            UpdateCaretColor();
            ApplyFormatting();
            if (Block.Type == BlockType.Math) QueueMathRender(immediate: true);
        };
        Loaded += (_, _) =>
        {
            UpdateCaretColor();
            ApplyFormatting();
            FixDisplayedSizes(); // sizes picked by hand, if loading reset them
            if (Block.Type == BlockType.Math) QueueMathRender(immediate: true);
        };

        // Style first: changing the control's font can reset the document's formatting, which Render then applies (so
        // the style needn't format the empty document as well).
        _formatKey = (block.Type, ActualTheme);
        ApplyStyle();
        Render();
    }

    /// <summary>
    /// Listened to only while the box has focus: selecting across blocks changes the selection in every block on the
    /// page, and an event for each of them kept Quill busy long after the keys stopped.
    /// </summary>
    private void OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        // Selection changes arrive before the text change while typing, so look at the editor's own text.
        var editorText = ReadDocumentText();
        if (_slash?.IsOpen == true && SlashCommands.FindTrigger(editorText, Doc.Selection.StartPosition) != _slashIndex) CloseSlashMenu();
        // Moving the caret away (not typing) drops a size picked for the next text.
        if (_hasTypedSize && editorText == _lastText && (SelectionLength > 0 || SelectionStart != _typedSizeAt)) _hasTypedSize = false;
        _host.FormatChanged(this);
    }

    // =====================================================================================  text access

    public int SelectionStart => Math.Clamp(Doc.Selection.StartPosition, 0, Block.Text.Length);
    public int SelectionEnd => Math.Clamp(Doc.Selection.EndPosition, SelectionStart, Block.Text.Length);
    public int SelectionLength => SelectionEnd - SelectionStart;

    /// <summary>The document text, with paragraph marks and soft breaks as "\n" (one character each, so offsets match the model).</summary>
    private string ReadDocumentText()
    {
        Doc.GetText(TextGetOptions.None, out var text);
        var story = Doc.GetRange(0, 0);
        story.Expand(TextRangeUnit.Story);
        var length = Math.Max(0, story.EndPosition - 1); // the story always ends with a paragraph mark
        if (text.Length > length) text = text[..length];
        return text.Replace('\r', '\n').Replace('\v', '\n');
    }

    /// <summary>Puts the block's text and formatting into the editor (resets the editor's undo history).</summary>
    private void Render(int? selectionStart = null, int? selectionEnd = null)
    {
        _updating = true;
        try
        {
            // In one go: the editor queues an event for every change to its document, and a page being typed on very fast
            // then spends most of its time on those.
            Doc.BatchDisplayUpdates();
            // Line breaks inside a block are soft breaks, so the block stays one paragraph (alignment applies to all of it).
            Doc.SetText(TextSetOptions.None, Block.Text.Replace('\n', '\v'));
            _lastText = Block.Text;
            _links = Block.Spans.Where(s => s.Style.Link is not null).ToList();
            _hasTypedSize = false;
            _formatKey = null;
            ApplyFormatting();
            Doc.ClearUndoRedoHistory();
            if (selectionStart is { } a)
            {
                var len = Block.Text.Length;
                Doc.Selection.SetRange(Math.Clamp(a, 0, len), Math.Clamp(selectionEnd ?? a, 0, len));
            }
        }
        finally
        {
            Doc.ApplyDisplayUpdates();
            _updating = false;
        }
    }

    /// <summary>Replaces the block's text (and formatting) from code.</summary>
    public void SetText(string text, List<TextSpan>? spans = null)
    {
        Block.Text = text;
        Block.Spans = RichText.Normalize(spans, text.Length);
        Render();
    }

    private void UpdateCaretColor() => _caret.Fill = new SolidColorBrush(ToColor(DefaultTextColor));

    private bool IsDark => ActualTheme == ElementTheme.Dark;
    private uint DefaultTextColor => IsDark ? 0xFFFFFFFFu : 0xFF1B1B1Fu;
    private uint LinkColor => IsDark ? 0xFF8AB4F8u : 0xFF1A73E8u;
    private static Windows.UI.Color ToColor(uint argb) => Windows.UI.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static uint ToArgb(Windows.UI.Color c) => (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);

    /// <summary>Paragraph style defaults for the block type.</summary>
    private (double Size, int Weight, bool Italic) BaseStyle => Block.Type switch
    {
        BlockType.Title => (32, 400, false),
        BlockType.Subtitle => (19, 400, false),
        BlockType.Heading1 => (28, 600, false),
        BlockType.Heading2 => (22, 600, false),
        BlockType.Heading3 => (18, 600, false),
        BlockType.Quote => (11, 400, true),
        BlockType.Math => (14, 400, false),
        BlockType.Code => (13, 400, false),
        _ => (11, 400, false),
    };

    /// <summary>The style's size in the points the document uses. Code and LaTeX sizes are meant as pixels.</summary>
    private double DocumentSize => Block.IsRich ? BaseStyle.Size : BaseStyle.Size * 72 / 96;

    /// <summary>Applies the paragraph style and then every formatting run to the editor's text.</summary>
    private void ApplyFormatting()
    {
        var key = (Block.Type, ActualTheme);
        if (_formatKey == key) return;
        // Picking another paragraph style (Normal text, Title, Heading...) sets the text to that style's size,
        // as in Google Docs: sizes picked by hand don't carry over into the new style.
        var styleChanged = _formatKey is { } previous && previous.Type != Block.Type;
        if (styleChanged && Block.Spans.Any(s => s.Style.Size is not null))
            Block.Spans = RichText.Normalize(Block.Spans.Select(s => s with { Style = s.Style with { Size = null } }), Block.Text.Length);
        _formatKey = key;
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var (_, weight, italic) = BaseStyle;
            var size = DocumentSize;
            try
            {
                // The editor's default size is what it falls back on for new text; keep it the style's size.
                var def = Doc.GetDefaultCharacterFormat();
                def.Size = (float)size;
                Doc.SetDefaultCharacterFormat(def);
            }
            catch (Exception ex) { App.Log("Setting the default text size failed: " + ex.Message); }
            var all = Doc.GetRange(0, 0);
            all.Expand(TextRangeUnit.Story);
            var f = all.CharacterFormat;
            // Only what isn't like that already (mixed formatting never is): each of these is a change to the document.
            if (Math.Abs(f.Size - (float)size) > 0.01f) f.Size = (float)size;
            if (f.Weight != weight) f.Weight = weight;
            var slant = italic ? FormatEffect.On : FormatEffect.Off;
            if (f.Italic != slant) f.Italic = slant;
            if (f.Underline != UnderlineType.None) f.Underline = UnderlineType.None;
            if (f.Strikethrough != FormatEffect.Off) f.Strikethrough = FormatEffect.Off;
            f.ForegroundColor = ToColor(Block.Type == BlockType.Subtitle ? 0xFF80868Bu : DefaultTextColor);
            f.BackgroundColor = Microsoft.UI.Colors.Transparent;

            if (Block.IsRich)
            {
                foreach (var span in RichText.Normalize(Block.Spans, Block.Text.Length))
                {
                    var st = span.Style;
                    var rf = Doc.GetRange(span.Start, span.End).CharacterFormat;
                    if (st.Bold) rf.Weight = BoldWeight;
                    if (st.Italic) rf.Italic = italic ? FormatEffect.Off : FormatEffect.On; // in a quote, "italic" sets text upright
                    if (st.Underline || st.Link is not null) rf.Underline = UnderlineType.Single;
                    if (st.Strikethrough) rf.Strikethrough = FormatEffect.On;
                    if (st.Color is { } c) rf.ForegroundColor = ToColor(c);
                    else if (st.Link is not null) rf.ForegroundColor = ToColor(LinkColor);
                    if (st.Highlight is { } h) rf.BackgroundColor = ToColor(TextPalette.HighlightFor(h, IsDark));
                    if (st.Size is { } sz) rf.Size = (float)sz;
                }
            }
            ApplyParagraphFormat();

            // With the caret in the block, what you type next (and the size box) follows the new style too.
            if (styleChanged && Doc.Selection.Length == 0) Doc.Selection.CharacterFormat.Size = (float)size;
            if (styleChanged) _hasTypedSize = false;
        }
        catch (Exception ex) { App.Log("Applying text formatting failed: " + ex); }
        finally { _updating = wasUpdating; }
    }

    /// <summary>
    /// Puts the block's sizes back on any text the editor shows at another size. The editor can change how big text
    /// looks by itself (after zooming, or text it formatted with its own default), while the block and the size box
    /// still say the right size. Only ranges that are clearly off are touched, so it doesn't fill the undo history.
    /// </summary>
    public void FixDisplayedSizes()
    {
        if (_updating || !Block.IsRich || Block.Text.Length == 0) return;
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var baseSize = BaseStyle.Size;
            foreach (var (start, end, style) in RichText.Segments(Block.Text, Block.Spans))
            {
                var want = (float)(style.Size ?? baseSize);
                var range = Doc.GetRange(start, end);
                var shown = range.CharacterFormat.Size;
                // Undefined: the range has several sizes, so at least part of it is wrong.
                if (shown > 0 && shown != TextConstants.UndefinedFloatValue && Math.Abs(shown - want) < 0.75f) continue;
                range.CharacterFormat.Size = want;
            }
        }
        catch (Exception ex) { App.Log("Fixing displayed text sizes failed: " + ex.Message); }
        finally { _updating = wasUpdating; }
    }

    private void ApplyParagraphFormat()
    {
        var all = Doc.GetRange(0, 0);
        all.Expand(TextRangeUnit.Story);
        var p = all.ParagraphFormat;
        p.Alignment = Block.Align switch
        {
            TextAlign.Center => ParagraphAlignment.Center,
            TextAlign.Right => ParagraphAlignment.Right,
            TextAlign.Justify => ParagraphAlignment.Justify,
            _ => ParagraphAlignment.Left,
        };
        var spacing = Block.LineSpacing;
        if (Math.Abs(spacing - 1) < 0.01) p.SetLineSpacing(LineSpacingRule.Single, 1);
        else if (Math.Abs(spacing - 1.5) < 0.01) p.SetLineSpacing(LineSpacingRule.OneAndHalf, 1.5f);
        else if (Math.Abs(spacing - 2) < 0.01) p.SetLineSpacing(LineSpacingRule.Double, 2);
        else p.SetLineSpacing(LineSpacingRule.Multiple, (float)spacing);
    }

    /// <summary>Reads the editor's text and formatting back into the block.</summary>
    private void SyncFromEditor()
    {
        var text = ReadDocumentText();
        var oldText = _lastText;
        var oldSpans = Block.Spans;
        (int Start, int Length)? inserted = null;
        if (text != _lastText)
        {
            inserted = InsertedRange(_lastText, text);
            _links = RichText.TrackEdit(_links, _lastText, text);
            // Text typed right after a link picks up its blue underline from the character before; take that off.
            if (inserted is { } r && r.Length > 0 && LinkAt(r.Start) is null && _links.Any(l => l.End == r.Start))
            {
                var wasUpdating = _updating;
                _updating = true;
                var f = Doc.GetRange(r.Start, r.Start + r.Length).CharacterFormat;
                f.Underline = UnderlineType.None;
                if (ToArgb(f.ForegroundColor) == LinkColor) f.ForegroundColor = ToColor(DefaultTextColor);
                _updating = wasUpdating;
            }
            _lastText = text;
        }
        Block.Text = text;
        if (Block.IsRich)
        {
            // Sizes come from the block, not the editor (see RichText.TrackSizes); everything else is read back.
            var sizes = RichText.TrackSizes(oldSpans, oldText, text, _hasTypedSize, _typedSize);
            if (_sizesFromEditor)
            {
                _sizesFromEditor = false;
                ReadEditorSizes(sizes);
            }
            Block.Spans = RichText.WithSizes(ReadSpans(text.Length), sizes);
            if (inserted is { } ins && ins.Length > 0)
            {
                // Show new text (typed or pasted) at the size it's stored with.
                var wasUpdating = _updating;
                _updating = true;
                try
                {
                    var format = Doc.GetRange(ins.Start, ins.Start + ins.Length).CharacterFormat;
                    var want = (float)(sizes[ins.Start] ?? BaseStyle.Size);
                    if (Math.Abs(format.Size - want) > 0.01f) format.Size = want;
                }
                catch (Exception ex) { App.Log("Sizing new text failed: " + ex.Message); }
                finally { _updating = wasUpdating; }
                _hasTypedSize = false;
            }
        }
        else Block.Spans = new List<TextSpan>();
        Block.Align = Doc.GetRange(0, 0).ParagraphFormat.Alignment switch
        {
            ParagraphAlignment.Center => TextAlign.Center,
            ParagraphAlignment.Right => TextAlign.Right,
            ParagraphAlignment.Justify => TextAlign.Justify,
            _ => TextAlign.Left,
        };
    }

    /// <summary>
    /// After undo/redo: takes the editor's sizes where they clearly differ from <paramref name="sizes"/>. Small
    /// differences are the editor's rounding to screen pixels (it depends on the zoom level), not a real change.
    /// </summary>
    private void ReadEditorSizes(double?[] sizes)
    {
        var baseSize = BaseStyle.Size;
        try
        {
            for (var i = 0; i < sizes.Length; i++)
            {
                var reported = Doc.GetRange(i, i + 1).CharacterFormat.Size;
                if (reported <= 0 || reported == TextConstants.UndefinedFloatValue) continue;
                if (Math.Abs(reported - (sizes[i] ?? baseSize)) < 0.75) continue;
                var size = Math.Round(reported * 2) / 2;
                sizes[i] = Math.Abs(size - baseSize) < 0.75 ? null : size;
            }
        }
        catch (Exception ex) { App.Log("Reading sizes after undo failed: " + ex.Message); }
    }

    private static (int Start, int Length)? InsertedRange(string oldText, string newText)
    {
        var max = Math.Min(oldText.Length, newText.Length);
        var prefix = 0;
        while (prefix < max && oldText[prefix] == newText[prefix]) prefix++;
        var suffix = 0;
        while (suffix < max - prefix && oldText[^(suffix + 1)] == newText[^(suffix + 1)]) suffix++;
        var length = newText.Length - suffix - prefix;
        return length > 0 ? (prefix, length) : null;
    }

    /// <summary>Formatting runs of the editor text, plus the tracked links.</summary>
    private List<TextSpan> ReadSpans(int length)
    {
        var runs = new List<TextSpan>();
        var r = Doc.GetRange(0, 0);
        var pos = 0;
        var guard = 0;
        while (pos < length && guard++ < 100_000)
        {
            r.SetRange(pos, pos);
            r.MoveEnd(TextRangeUnit.CharacterFormat, 1);
            var end = Math.Clamp(r.EndPosition, pos + 1, length);
            r.SetRange(pos, end);
            var style = ReadStyle(r.CharacterFormat);
            if (style is null)
            {
                // Mixed formatting (the run unit didn't split it): read character by character.
                for (var i = pos; i < end; i++)
                {
                    r.SetRange(i, i + 1);
                    runs.Add(new TextSpan(i, 1, ReadStyle(r.CharacterFormat) ?? TextStyle.Plain));
                }
            }
            else runs.Add(new TextSpan(pos, end - pos, style));
            pos = end;
        }

        // Links aren't stored in the editor (its hyperlinks add hidden text): lay the tracked ones over the runs.
        // Their blue underline is the link's look, not underline formatting.
        var spans = RichText.Normalize(runs, length);
        foreach (var link in _links)
            spans = RichText.Restyle(spans, length, link.Start, link.End, s => s with { Link = link.Style.Link, Underline = false });
        return spans;
    }

    private TextStyle? ReadStyle(ITextCharacterFormat f)
    {
        var weight = f.Weight;
        var italic = f.Italic;
        var underline = f.Underline;
        var strike = f.Strikethrough;
        var size = f.Size;
        if (weight == TextConstants.UndefinedInt32Value || italic == FormatEffect.Undefined || underline == UnderlineType.Undefined
            || strike == FormatEffect.Undefined || size <= 0 || size == TextConstants.UndefinedFloatValue)
            return null;
        var fg = f.ForegroundColor;
        var bg = f.BackgroundColor;
        if (fg.Equals(TextConstants.UndefinedColor) || bg.Equals(TextConstants.UndefinedColor)) return null;
        var (_, _, baseItalic) = BaseStyle;
        return new TextStyle
        {
            Bold = weight >= BoldWeight,
            Italic = (italic == FormatEffect.On) != baseItalic,
            Underline = underline != UnderlineType.None,
            Strikethrough = strike == FormatEffect.On,
            Color = TextPalette.MatchText(ToArgb(fg)),
            Highlight = TextPalette.MatchHighlight(ToArgb(bg)),
            // Size: filled in from the block by SyncFromEditor; the editor's figure depends on the zoom level.
        };
    }

    private TextSpan? LinkAt(int index) => _links.FirstOrDefault(l => index >= l.Start && index < l.End)
        // The caret just after the last character of a link still counts as "in" it.
        ?? _links.FirstOrDefault(l => index == l.End && index > 0);

    private static async Task OpenLinkAsync(string link)
    {
        try
        {
            if (Links.ToOpenableUri(link) is { } uri) await Launcher.LaunchUriAsync(uri);
            else App.Log("Not opening link (only web and email links open): " + link);
        }
        catch (Exception ex) { App.Log("Opening link failed: " + ex); }
    }

    private void Changed()
    {
        FixDisplayedSizes();
        _host.BlockChanged(Block);
        _host.FormatChanged(this);
        _caret.Update(); // a size or spacing change moves the text under the caret
    }

    // =====================================================================================  formatting commands (formatting bar)

    public FormatState GetFormatState()
    {
        var rich = Block.IsRich;
        var f = Doc.Selection.CharacterFormat;
        var (_, _, baseItalic) = BaseStyle;
        var link = LinkAt(SelectionStart);
        return new FormatState(
            Block.Type, rich,
            Bold: rich && f.Weight != TextConstants.UndefinedInt32Value && f.Weight >= BoldWeight,
            Italic: rich && f.Italic != FormatEffect.Undefined && (f.Italic == FormatEffect.On) != baseItalic,
            Underline: rich && f.Underline is not (UnderlineType.None or UnderlineType.Undefined) && link is null,
            Size: SelectionFontSize(),
            Link: link?.Style.Link,
            Block.Align, Block.LineSpacing, SelectionLength > 0);
    }

    /// <summary>Formats the selection (or, with no selection, what you type next) and saves.</summary>
    private void FormatSelection(Action<ITextCharacterFormat> change)
    {
        if (!Block.IsRich) return;
        change(Doc.Selection.CharacterFormat);
        SyncFromEditor();
        Changed();
    }

    public void ToggleBold() => FormatSelection(f =>
        f.Weight = f.Weight != TextConstants.UndefinedInt32Value && f.Weight >= BoldWeight ? BaseStyle.Weight : BoldWeight);

    public void ToggleItalic() => FormatSelection(f =>
        f.Italic = f.Italic == FormatEffect.On ? FormatEffect.Off : FormatEffect.On);

    public void ToggleUnderline() => FormatSelection(f =>
        f.Underline = f.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single);

    public void SetTextColor(uint? argb) => FormatSelection(f =>
        f.ForegroundColor = ToColor(argb ?? (Block.Type == BlockType.Subtitle ? 0xFF80868Bu : DefaultTextColor)));

    public void SetHighlight(uint? argb) => FormatSelection(f =>
        f.BackgroundColor = argb is { } h ? ToColor(TextPalette.HighlightFor(h, IsDark)) : Microsoft.UI.Colors.Transparent);

    /// <summary>
    /// The font size at the caret (what typing would use) or at the start of the selection. Read from the block, not
    /// the editor: the editor reports sizes rounded to whole screen pixels, so its figure changed with the zoom level.
    /// </summary>
    public double CurrentFontSize
    {
        get
        {
            if (!Block.IsRich) return BaseStyle.Size;
            int start = SelectionStart, length = Block.Text.Length;
            double? size;
            if (SelectionLength > 0) size = SizeAt(start);
            else if (_hasTypedSize && start == _typedSizeAt) size = _typedSize;
            else size = start > 0 ? SizeAt(start - 1) : length > 0 ? SizeAt(0) : null;
            return size ?? BaseStyle.Size;
        }
    }

    private double? SizeAt(int index) => RichText.StyleAt(Block.Spans, index).Size;

    /// <summary>The size box's figure: the size at the caret, or of the selected text (null when it has several sizes).</summary>
    private double? SelectionFontSize()
    {
        if (SelectionLength == 0) return CurrentFontSize;
        var first = SizeAt(SelectionStart);
        for (var i = SelectionStart + 1; i < SelectionEnd; i++)
            if (SizeAt(i) != first) return null;
        return first ?? BaseStyle.Size;
    }

    public void SetFontSize(double size)
    {
        if (!Block.IsRich) return;
        SyncFromEditor();
        size = Math.Clamp(Math.Round(size * 2) / 2, 6, 96);
        double? stored = Math.Abs(size - BaseStyle.Size) < 0.01 ? null : size;
        var wasUpdating = _updating;
        _updating = true;
        try { Doc.Selection.CharacterFormat.Size = (float)size; }
        finally { _updating = wasUpdating; }
        if (SelectionLength > 0)
            Block.Spans = RichText.Restyle(Block.Spans, Block.Text.Length, SelectionStart, SelectionEnd, s => s with { Size = stored });
        else
        {
            _hasTypedSize = true;
            _typedSize = stored;
            _typedSizeAt = SelectionStart;
        }
        Changed();
    }

    /// <summary>Links the selection to <paramref name="url"/> (null removes the link). With no selection: edits the link
    /// under the caret, or inserts <paramref name="text"/> (or the address) as a new link.</summary>
    public void SetLink(string? url, string? text = null)
    {
        if (!Block.IsRich) return;
        SyncFromEditor();
        url = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        int start = SelectionStart, end = SelectionEnd;
        if (start == end)
        {
            if (LinkAt(start) is { } existing)
            {
                start = existing.Start;
                end = existing.End;
            }
            else if (url is not null)
            {
                var insert = string.IsNullOrWhiteSpace(text) ? url : text!;
                _updating = true;
                Doc.Selection.TypeText(insert);
                _updating = false;
                SyncFromEditor();
                end = start + insert.Length;
            }
        }
        if (end <= start) return;
        Block.Spans = RichText.Restyle(Block.Spans, Block.Text.Length, start, end, s => s with { Link = url });
        Render(end, end);
        Changed();
    }

    /// <summary>Clears character formatting (links stay) from the selection, or from the whole block when nothing is selected.</summary>
    public void ClearFormatting()
    {
        if (!Block.IsRich) return;
        SyncFromEditor();
        int start = SelectionStart, end = SelectionEnd;
        var whole = start == end;
        Block.Spans = RichText.Restyle(Block.Spans, Block.Text.Length, whole ? 0 : start, whole ? Block.Text.Length : end,
            s => new TextStyle { Link = s.Link });
        Render(start, end);
        Changed();
    }

    public void SetAlign(TextAlign align)
    {
        Block.Align = align;
        ApplyParagraphFormat();
        Changed();
    }

    public void SetLineSpacing(double spacing)
    {
        Block.LineSpacing = spacing;
        ApplyParagraphFormat();
        Changed();
    }

    /// <summary>Puts the keyboard focus back in the text without moving the selection.</summary>
    public void Refocus()
    {
        if (_box.Visibility == Visibility.Visible) _box.Focus(FocusState.Programmatic);
    }

    /// <summary>Where character <paramref name="index"/> is, relative to the editor.</summary>
    public Rect CharacterRect(int index)
    {
        try
        {
            Doc.GetRange(index, index).GetRect(PointOptions.ClientCoordinates, out var rect, out _);
            // Some builds report physical pixels; bring an obviously oversized result back to DIPs.
            var scale = XamlRoot?.RasterizationScale ?? 1;
            if (scale > 1 && (rect.Left > _box.ActualWidth * 1.2 || rect.Top > _box.ActualHeight * 1.2))
                rect = new Rect(rect.X / scale, rect.Y / scale, rect.Width / scale, rect.Height / scale);
            return new Rect(rect.X + _box.Padding.Left, rect.Y + _box.Padding.Top, rect.Width, rect.Height);
        }
        catch { return new Rect(0, 0, 0, _box.ActualHeight); }
    }

    /// <summary>
    /// The gap between lines nearest to character <paramref name="index"/>, as a distance from the top of the block:
    /// above its line, or below it if the character is near the line's end.
    /// </summary>
    public double LineGapAt(int index)
    {
        if (index <= 0 || Block.Type == BlockType.Math) return 0;
        var r = CharacterRect(Math.Min(index, Block.Text.Length));
        if (r.Height <= 0) return 0;
        try
        {
            var y = r.X > _box.ActualWidth / 2 ? r.Bottom : r.Top;
            return _box.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, y)).Y;
        }
        catch { return 0; }
    }

    // =====================================================================================  block style

    private (BlockType Type, int Indent, bool Checked, int Number)? _styledAs;

    /// <summary>
    /// <see cref="ApplyStyle"/>, unless the block already looks like that. Adding or removing a block goes over the whole
    /// page to renumber lists: restyling every block each time made a long page slower with every line.
    /// </summary>
    public void UpdateStyle(int listNumber = 0)
    {
        if (_styledAs != (Block.Type, Block.Indent, Block.Checked, listNumber)) ApplyStyle(listNumber);
    }

    public void ApplyStyle(int listNumber = 0)
    {
        var b = Block;
        _styledAs = (b.Type, b.Indent, b.Checked, listNumber);
        double top = b.Type switch
        {
            BlockType.Title => 16,
            BlockType.Heading1 => 14,
            BlockType.Heading2 => 10,
            BlockType.Heading3 => 6,
            _ => 0,
        };
        var (size, _, _) = BaseStyle;
        // The document formatting (ApplyFormatting) is what shows, but text can fall back to the control's font, for
        // example while a page loads. Controls measure in pixels and documents in points, so convert: the same number
        // in both made that text three quarters of the size it should be.
        _box.FontSize = DocumentSize * 96 / 72;
        var family = b.Type is BlockType.Code or BlockType.Math ? MonoFont : TextFont;
        if (_box.FontFamily != family) _box.FontFamily = family;
        _box.DisabledFormattingAccelerators = b.IsRich ? DisabledFormattingAccelerators.None : DisabledFormattingAccelerators.All;
        _box.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _box.Margin = new Thickness(b.Type == BlockType.Quote ? 12 : 0, 0, 0, 0);
        _box.PlaceholderText = b.Type switch
        {
            BlockType.Title => "Title",
            BlockType.Subtitle => "Subtitle",
            BlockType.Heading1 => "Heading 1",
            BlockType.Heading2 => "Heading 2",
            BlockType.Heading3 => "Heading 3",
            BlockType.Checklist => "To-do",
            BlockType.Bullet or BlockType.Numbered => "List",
            BlockType.Code => "Code",
            BlockType.Math => @"LaTeX equation, e.g. \frac{a}{b} + \sqrt{x}",
            _ => "",
        };
        _box.Opacity = b.Type == BlockType.Checklist && b.Checked ? 0.55 : 1;
        _quoteBar.Visibility = b.Type == BlockType.Quote ? Visibility.Visible : Visibility.Collapsed;
        Margin = new Thickness(0, top, 0, 0);
        ApplyFormatting();

        var indent = b.IsList ? b.Indent * 24.0 : 0;
        _gutter.Margin = new Thickness(indent, 0, 0, 0);
        _gutter.Content = b.Type switch
        {
            BlockType.Bullet => Marker((b.Indent % 3) switch { 0 => "•", 1 => "◦", _ => "▪" }, size),
            BlockType.Numbered => Marker(listNumber + ".", size),
            BlockType.Checklist => CheckBoxFor(b),
            _ => null,
        };

        if (b.Type == BlockType.Code) EnsureCodeFooter();
        if (_codeFooter is not null) _codeFooter.Visibility = b.Type == BlockType.Code ? Visibility.Visible : Visibility.Collapsed;

        if (b.Type == BlockType.Math)
        {
            EnsureMathPreview();
            QueueMathRender(immediate: _renderedLatex is null);
        }
        UpdateMathLayout();
    }

    private static TextBlock Marker(string text, double size) => new()
    {
        Text = text, FontSize = size * 96 / 72, MinWidth = 22, // points to pixels, like the text beside it
        TextAlignment = TextAlignment.Right,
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
        if (_box.Visibility != Visibility.Visible)
        {
            // A rendered math block hides its source until you edit it; it has to be laid out before it can take focus.
            _box.Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(() => FocusText(caretAtEnd, caret));
            return;
        }
        _box.Focus(FocusState.Programmatic);
        var pos = Math.Clamp(caret ?? (caretAtEnd ? Block.Text.Length : 0), 0, Block.Text.Length);
        Doc.Selection.SetRange(pos, pos);
    }

    // =====================================================================================  selection across blocks

    private SolidColorBrush? _unfocusedHighlight;
    private bool _showingSelection;
    /// <summary>The box shows its selection as if it had focus.</summary>
    private bool _highlightChanged;

    /// <summary>Focuses the block with [<paramref name="start"/>, <paramref name="end"/>) selected.</summary>
    public void SelectRange(int start, int end)
    {
        FocusText(caret: start);
        var len = Block.Text.Length;
        Doc.Selection.SetRange(Math.Clamp(start, 0, len), Math.Clamp(end, 0, len));
    }

    /// <summary>
    /// Shows part of a selection that runs across blocks. Only the focused text box normally shows its selection,
    /// so the others get the same highlight while they're unfocused. <paramref name="setRange"/> false leaves the
    /// range to the box (the one a drag started in, which is still selecting).
    /// </summary>
    public void ShowSelection(int start, int end, bool setRange = true)
    {
        _showingSelection = true;
        if (!_highlightChanged)
        {
            _unfocusedHighlight = _box.SelectionHighlightColorWhenNotFocused;
            _box.SelectionHighlightColorWhenNotFocused = _box.SelectionHighlightColor
                ?? Palette.Get("TextControlSelectionHighlightColor") as SolidColorBrush;
            _highlightChanged = true;
        }
        var len = Block.Text.Length;
        if (!setRange || len == 0) return;
        _updating = true;
        try { Doc.Selection.SetRange(Math.Clamp(start, 0, len), Math.Clamp(end, 0, len)); }
        finally { _updating = false; }
    }

    /// <summary>Ends <see cref="ShowSelection"/>: an unfocused block drops its part of the selection.</summary>
    public void HideSelection()
    {
        if (!_showingSelection) return;
        _showingSelection = false;
        if (_box.FocusState != FocusState.Unfocused) { RestoreHighlight(); return; }
        // With nothing selected the highlight doesn't show, so its colour waits until the box has focus: a long page's
        // worth of boxes made selecting everything slow.
        if (Doc.Selection.Length == 0) return;
        var start = SelectionStart;
        _updating = true;
        try { Doc.Selection.SetRange(start, start); }
        finally { _updating = false; }
    }

    /// <summary>Goes back to the box's own look for a selection without focus.</summary>
    private void RestoreHighlight()
    {
        if (!_highlightChanged || _showingSelection) return;
        _highlightChanged = false;
        _box.SelectionHighlightColorWhenNotFocused = _unfocusedHighlight;
    }

    /// <summary>Deletes the selected text (Ctrl+X across blocks; the editor's own undo can bring it back).</summary>
    public void DeleteSelectedText()
    {
        if (SelectionLength == 0) return;
        Doc.Selection.SetText(TextSetOptions.None, "");
    }

    /// <summary>The character offset under <paramref name="point"/> (in the text box's coordinates); above or below the box is its start or end.</summary>
    public int OffsetAt(Point point)
    {
        var len = Block.Text.Length;
        if (point.Y < 0) return 0;
        if (point.Y >= _box.ActualHeight) return len;
        try
        {
            // Client coordinates start inside the box's padding (see SmoothCaret).
            var client = new Point(Math.Max(0, point.X - _box.Padding.Left), Math.Max(0, point.Y - _box.Padding.Top));
            return Math.Clamp(Doc.GetRangeFromPoint(client, PointOptions.ClientCoordinates).StartPosition, 0, len);
        }
        catch { return point.Y < _box.ActualHeight / 2 ? 0 : len; }
    }

    private void OnTextChanged(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        // When the theme changes, the text box puts its own text colour on everything, colours picked by hand included,
        // and says so here before the theme change is announced. Put the block's colours back instead of storing that.
        if (_formatKey is { } shown && shown.Theme != ActualTheme && ReadDocumentText() == _lastText)
        {
            ApplyFormatting();
            return;
        }
        var before = Block.Text;
        var spansBefore = Block.Spans;
        SyncFromEditor();
        var text = Block.Text;
        if (text == before)
        {
            // A formatting-only change (Ctrl+B and friends), or the echo of a programmatic update.
            if (!spansBefore.SequenceEqual(Block.Spans)) Changed();
            return;
        }

        // Markdown-style shortcuts typed at the very start of a paragraph. The editor raises TextChanged a moment
        // after typing, and a fast typist (or a busy PC) can get past "- " before it does, so look at what this change
        // typed, not at where the caret is now: a shortcut counts when the typing completed its prefix.
        var typed = InsertedRange(before, text);
        var pasted = _pasting;
        _pasting = false;
        if (Block.Type is BlockType.Paragraph or BlockType.Bullet or BlockType.Numbered && typed is { } ins && !pasted
            && text.AsSpan(ins.Start, ins.Length).IndexOf('\n') < 0)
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
                if (ins.Start >= prefix.Length || ins.Start + ins.Length < prefix.Length) break; // not typed just now
                if (Block.Type == type) break;
                if (Block.Type != BlockType.Paragraph && !(type == BlockType.Checklist && Block.Type == BlockType.Bullet)) break;
                // Keep the caret after what was typed past the prefix.
                var caret = Math.Max(0, SelectionStart - prefix.Length);
                SetText(text[prefix.Length..], RichText.Slice(Block.Spans, prefix.Length, text.Length));
                _host.ChangeType(this, type);
                FocusText(caret: caret);
                return;
            }
            // "```" makes a code block; anything typed after it before the editor caught up goes into the code.
            if (Block.Type == BlockType.Paragraph && text.StartsWith("```", StringComparison.Ordinal) && ins.Start < 3 && ins.Start + ins.Length >= 3)
            {
                var caret = Math.Max(0, SelectionStart - 3);
                SetText(text[3..]);
                _host.ChangeType(this, BlockType.Code);
                if (Block.Text.Length > 0) FocusText(caret: caret);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "---")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Divider);
                return;
            }
            if (Block.Type == BlockType.Paragraph && text == "$$")
            {
                SetText("");
                _host.ChangeType(this, BlockType.Math);
                FocusText();
                return;
            }
        }
        Changed();
        if (Block.Type == BlockType.Math) QueueMathRender();
        else if (Block.Type != BlockType.Code) UpdateSlashMenu();
    }

    /// <summary>Pastes plain text only, so pasted words take the formatting around the caret (not fonts from a web page).</summary>
    private async void OnPaste(object sender, TextControlPasteEventArgs e)
    {
        e.Handled = true;
        try
        {
            var content = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            var text = await content.GetTextAsync();
            if (string.IsNullOrEmpty(text)) return;
            if (!Block.IsRich || Block.Type == BlockType.Code) text = text.Replace("\t", "    ");
            var selection = Doc.Selection;
            _pasting = true; // pasted text doesn't run Markdown shortcuts
            selection.SetText(TextSetOptions.None, text.Replace("\r\n", "\v").Replace('\r', '\v').Replace('\n', '\v'));
            selection.Collapse(false);
        }
        catch (Exception ex) { App.Log("Paste failed: " + ex); }
    }

    // =====================================================================================  "/" command menu

    private void UpdateSlashMenu()
    {
        var text = Block.Text;
        var caret = SelectionStart;
        var trigger = SlashCommands.FindTrigger(text, caret);
        if (trigger < 0 || trigger == _dismissedSlash)
        {
            if (trigger < 0) _dismissedSlash = -1;
            CloseSlashMenu();
            return;
        }
        if (_slash is null)
        {
            _slash = new SlashMenu();
            _slash.Chosen += RunSlashCommand;
        }
        if (_slash.IsOpen && trigger != _slashIndex) _slash.Close();
        _slashIndex = trigger;
        var query = text.Substring(trigger + 1, caret - trigger - 1);
        if (!_slash.Show(_box, CharacterRect(trigger), query)) _slashIndex = -1;
    }

    private void CloseSlashMenu()
    {
        _slash?.Close();
        _slashIndex = -1;
    }

    private void RunSlashCommand(SlashCommand cmd)
    {
        // Remove "/query" from the text first.
        var text = Block.Text;
        var start = Math.Clamp(_slashIndex < 0 ? SlashCommands.FindTrigger(text, SelectionStart) : _slashIndex, 0, text.Length);
        var end = Math.Clamp(SelectionStart, start, text.Length);
        _slashIndex = -1;
        SetText(text[..start] + text[end..], RichText.Concat(RichText.Slice(Block.Spans, 0, start), start, RichText.Slice(Block.Spans, end, text.Length)));
        Doc.Selection.SetRange(start, start);
        _host.BlockChanged(Block);

        var now = DateTime.Now;
        switch (cmd.Action)
        {
            case SlashAction.InsertToday: InsertAtCaret(SlashCommands.FormatDate(now)); break;
            case SlashAction.InsertTomorrow: InsertAtCaret(SlashCommands.FormatDate(now.AddDays(1))); break;
            case SlashAction.InsertYesterday: InsertAtCaret(SlashCommands.FormatDate(now.AddDays(-1))); break;
            case SlashAction.InsertTime: InsertAtCaret(now.ToString("h:mm tt")); break;
            case SlashAction.PickDate: ShowDatePicker(); break;
            default: _host.ApplySlashCommand(this, cmd); break;
        }
    }

    /// <summary>Inserts <paramref name="value"/> at the caret (replacing any selection) and puts the caret after it.</summary>
    public void InsertAtCaret(string value)
    {
        Refocus();
        Doc.Selection.TypeText(value.Replace("\r\n", "\v").Replace('\n', '\v'));
        SyncFromEditor();
        _lastText = Block.Text;
        Changed();
    }

    private void ShowDatePicker()
    {
        var caret = SelectionStart;
        var calendar = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single };
        var flyout = new Flyout { Content = calendar, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var picked = false;
        calendar.SelectedDatesChanged += (_, e) =>
        {
            if (e.AddedDates.Count == 0) return;
            picked = true;
            flyout.Hide();
            var at = Math.Min(caret, Block.Text.Length);
            Doc.Selection.SetRange(at, at);
            InsertAtCaret(SlashCommands.FormatDate(e.AddedDates[0].Date));
        };
        flyout.Closed += (_, _) => { if (!picked) FocusText(caret: caret); };
        var r = CharacterRect(caret);
        flyout.ShowAt(_box, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = new Point(r.Left, r.Bottom) });
    }

    // =====================================================================================  math preview

    private void EnsureMathPreview()
    {
        if (_mathPanel is not null) return;
        _mathImage = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = Core.Export.PageLayout.ContentWidth - 48 };
        _mathPanel = new Border
        {
            Child = _mathImage,
            Padding = new Thickness(8, 6, 8, 6),
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        ToolTipService.SetToolTip(_mathPanel, "Tap to edit the equation");
        _mathPanel.Tapped += (_, e) => { FocusText(); e.Handled = true; };
        _mathPanel.PointerEntered += (_, _) => ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand);
        _mathPanel.PointerExited += (_, _) => ProtectedCursor = null;
        _content.Children.Add(_mathPanel);
    }

    private void QueueMathRender(bool immediate = false)
    {
        if (_mathPanel is null) return;
        StopMathTimer();
        if (immediate) { _ = RenderMathAsync(); return; }
        _mathTimer = DispatcherQueue.CreateTimer();
        _mathTimer.Interval = TimeSpan.FromMilliseconds(180);
        _mathTimer.IsRepeating = false;
        _mathTimer.Tick += OnMathTimer;
        _mathTimer.Start();
    }

    private void OnMathTimer(DispatcherQueueTimer sender, object e)
    {
        StopMathTimer();
        _ = RenderMathAsync();
    }

    /// <summary>Lets go of the timer too: the block and a timer holding each other would stay in memory for good.</summary>
    private void StopMathTimer()
    {
        if (_mathTimer is null) return;
        _mathTimer.Stop();
        _mathTimer.Tick -= OnMathTimer;
        _mathTimer = null;
    }

    private bool IsEditingMath => _box.FocusState != FocusState.Unfocused;

    /// <summary>Math blocks show the source while you edit (or while empty) and only the equation otherwise.</summary>
    private void UpdateMathLayout()
    {
        var math = Block.Type == BlockType.Math;
        if (_mathPanel is not null)
            _mathPanel.Visibility = math && _mathImage?.Source is not null && Block.Text.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var showSource = !math || IsEditingMath || Block.Text.Trim().Length == 0 || _mathImage?.Source is null;
        _box.Visibility = showSource ? Visibility.Visible : Visibility.Collapsed;

        // Code, and math while you edit it, sit in a padded grey card.
        var card = Block.Type == BlockType.Code || (math && showSource);
        _content.Background = card
            ? Palette.Get("SubtleFillColorSecondaryBrush")
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _content.Padding = card ? new Thickness(12, 10, 12, 10) : new Thickness(0);
        _content.CornerRadius = new CornerRadius(card ? 8 : 0);
        _content.Margin = new Thickness(0, card ? 4 : 0, 0, card ? 4 : 0);
    }

    // =====================================================================================  code block footer

    private Grid? _codeFooter;
    private ComboBox? _language;
    private bool _settingLanguage;

    /// <summary>Language picker and copy button under a code block.</summary>
    private void EnsureCodeFooter()
    {
        if (_codeFooter is not null) { SyncLanguage(); return; }
        _language = new ComboBox { FontSize = 12, MinWidth = 130, Padding = new Thickness(8, 2, 4, 2), MinHeight = 28 };
        ToolTipService.SetToolTip(_language, "Language");
        foreach (var l in CodeLanguages.All) _language.Items.Add(new ComboBoxItem { Content = l.Name, Tag = l.Id });
        _language.SelectionChanged += (_, _) =>
        {
            if (_settingLanguage || _language.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            Block.Language = id.Length == 0 ? null : id;
            _host.BlockChanged(Block);
        };

        var copyLabel = new TextBlock { Text = "Copy", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var copy = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { new FontIcon { Glyph = "\uE8C8", FontSize = 12 }, copyLabel },
            },
            Padding = new Thickness(10, 3, 10, 3), MinHeight = 28,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTipService.SetToolTip(copy, "Copy code");
        copy.Click += (_, _) =>
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(Block.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            copyLabel.Text = "Copied";
            var t = DispatcherQueue.CreateTimer();
            t.Interval = TimeSpan.FromSeconds(1.5);
            t.IsRepeating = false;
            t.Tick += (_, _) => copyLabel.Text = "Copy";
            t.Start();
        };

        _codeFooter = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        _codeFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _codeFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _codeFooter.Children.Add(_language);
        _codeFooter.Children.Add(copy);
        Grid.SetColumn(copy, 1);
        _content.Children.Add(_codeFooter);
        SyncLanguage();
    }

    private void SyncLanguage()
    {
        if (_language is null) return;
        var id = Block.Language ?? "";
        var item = _language.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == id);
        if (item is null)
        {
            // A language from imported Markdown that isn't in the list: keep it selectable.
            item = new ComboBoxItem { Content = CodeLanguages.NameOf(id), Tag = id };
            _language.Items.Add(item);
        }
        _settingLanguage = true;
        _language.SelectedItem = item;
        _settingLanguage = false;
    }

    private async Task RenderMathAsync()
    {
        if (_mathImage is null || Block.Type != BlockType.Math) return;
        var latex = Block.Text;
        var theme = ActualTheme;
        if (latex == _renderedLatex && theme == _renderedTheme && _mathImage.Source is not null) { UpdateMathLayout(); return; }
        var color = theme == ElementTheme.Dark ? 0xFFFFFFFFu : 0xFF1B1B1Fu;
        var scale = (float)Math.Clamp((XamlRoot?.RasterizationScale ?? 1.5) * 2, 2, 6);
        MathImage? img;
        try { img = await Task.Run(() => MathRenderer.Render(latex, 17, color, scale)); }
        catch (Exception ex)
        {
            App.Log("Math render failed: " + ex);
            img = null;
        }
        if (latex != Block.Text || Block.Type != BlockType.Math) return; // stale
        _renderedLatex = latex;
        _renderedTheme = theme;
        if (img is null || img.Png.Length == 0)
        {
            _mathImage.Source = null;
            UpdateMathLayout();
            return;
        }
        var bmp = new BitmapImage();
        using (var stream = new InMemoryRandomAccessStream())
        {
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(img.Png);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            await bmp.SetSourceAsync(stream);
        }
        if (latex != Block.Text) return;
        _mathImage.Source = bmp;
        _mathImage.Width = img.Width;
        _mathImage.Height = img.Height;
        ToolTipService.SetToolTip(_mathPanel, img.Error is null ? "Tap to edit the equation" : img.Error);
        UpdateMathLayout();
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>Takes in characters the text box hasn't raised TextChanged for yet. True if there were any.</summary>
    public bool CatchUp()
    {
        if (_updating || ReadDocumentText() == _lastText) return false;
        OnTextChanged(_box, new RoutedEventArgs());
        return true;
    }

    private static bool _waitingForFrame;
    private static readonly System.Diagnostics.Stopwatch SinceFrame = new();

    /// <summary>
    /// Whether to ignore a key that would add or remove a block, because the page hasn't been drawn since the last one
    /// that did. Windows hands over waiting keys before it draws, so on a long page they could pile up and leave the
    /// window frozen until every one was done. A held key gets one block per drawn frame. Single presses always count,
    /// except Enter on a line that's empty anyway once the window has been stuck for a second.
    /// </summary>
    private static bool TooFastToDraw(bool held, bool blankLine)
    {
        if (_waitingForFrame) return held || (blankLine && SinceFrame.ElapsedMilliseconds > 1000);
        _waitingForFrame = true;
        SinceFrame.Restart();
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnFrame;
        return false;

        static void OnFrame(object? sender, object e)
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnFrame;
            _waitingForFrame = false;
        }
    }

    /// <summary>
    /// Ctrl+Z after text selected across blocks was deleted or typed over. The editor only knows about its own block, so
    /// once its undo is back to the text from before the edit, the other blocks come back with the same key press.
    /// </summary>
    private bool UndoAcrossBlocks()
    {
        if (_host.JoinedText(this) is not { } joined) return false;
        if (!Doc.CanUndo()) return _host.UndoTextJoin(this);
        var before = ReadDocumentText();
        if (before == joined) return false; // only formatting to undo
        if (Block.IsRich) _sizesFromEditor = true;
        // Quill's own recolouring (a theme change) and sizing of new text are steps in the editor's undo too. Undoing
        // one shows nothing, so go on to the next.
        var look = Look();
        for (var i = 0; i < 100 && Doc.CanUndo(); i++)
        {
            Doc.Undo();
            if (ReadDocumentText() != before || !Look().SequenceEqual(look)) break;
        }
        if (ReadDocumentText() == joined)
        {
            _sizesFromEditor = false;
            _host.UndoTextJoin(this);
        }
        return true;

        // The text's formatting as the block would store it, and its size (mixed sizes read as one special value).
        List<TextSpan> Look()
        {
            var all = Doc.GetRange(0, 0);
            all.Expand(TextRangeUnit.Story);
            return ReadSpans(ReadDocumentText().Length).Append(new TextSpan(0, 0, new TextStyle { Size = all.CharacterFormat.Size })).ToList();
        }
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // The text box raises TextChanged a moment after typing, so a key that splits, joins or deletes blocks can
        // arrive before the block has the last few characters (a fast "word" + Enter). Catch up first, or the split
        // would write the older text back and lose them.
        if (e.Key is VirtualKey.Enter or VirtualKey.Back or VirtualKey.Delete or VirtualKey.Tab && CatchUp())
        {
            // A shortcut it ran ("---") can replace this block with a new one, which now has the caret.
            if (Parent is null) { e.Handled = true; return; }
        }

        var shift = IsDown(VirtualKey.Shift);
        var ctrl = IsDown(VirtualKey.Control);
        var alt = IsDown(VirtualKey.Menu);
        var caret = SelectionStart;
        var text = Block.Text;

        if (_host.TextSelectionKey(this, e.Key, ctrl, shift, alt)) { e.Handled = true; return; }
        if (ctrl && !shift && !alt && e.Key == VirtualKey.Z && UndoAcrossBlocks()) { e.Handled = true; return; }

        if (_slash?.IsOpen == true)
        {
            switch (e.Key)
            {
                case VirtualKey.Down: _slash.MoveSelection(1); e.Handled = true; return;
                case VirtualKey.Up: _slash.MoveSelection(-1); e.Handled = true; return;
                case VirtualKey.Enter:
                case VirtualKey.Tab:
                    _slash.CommitSelection(); e.Handled = true; return;
                case VirtualKey.Escape:
                    _dismissedSlash = _slashIndex;
                    CloseSlashMenu(); e.Handled = true; return;
            }
        }

        // Google Docs style formatting shortcuts (Ctrl+B / I / U are handled by the editor itself).
        if (ctrl && !alt && Block.IsRich)
        {
            switch ((int)e.Key)
            {
                case (int)VirtualKey.K when !shift: _host.EditLinkRequested(this); e.Handled = true; return;
                case (int)VirtualKey.Z:
                case (int)VirtualKey.Y:
                    _sizesFromEditor = true; break; // the editor's own undo/redo can change sizes
                case 220 when !shift: ClearFormatting(); e.Handled = true; return;                       // Ctrl+\
                case 190 when shift: SetFontSize(CurrentFontSize + 1); e.Handled = true; return;          // Ctrl+Shift+.
                case 188 when shift: SetFontSize(CurrentFontSize - 1); e.Handled = true; return;          // Ctrl+Shift+,
                case (int)VirtualKey.L when shift: SetAlign(TextAlign.Left); e.Handled = true; return;
                case (int)VirtualKey.E when shift: SetAlign(TextAlign.Center); e.Handled = true; return;
                case (int)VirtualKey.R when shift: SetAlign(TextAlign.Right); e.Handled = true; return;
                case (int)VirtualKey.J when shift: SetAlign(TextAlign.Justify); e.Handled = true; return;
                case 221 when !shift && Block.IsList: Indent(1); e.Handled = true; return;               // Ctrl+]
                case 219 when !shift && Block.IsList: Indent(-1); e.Handled = true; return;              // Ctrl+[
            }
        }

        var addsOrRemovesBlock = e.Key switch
        {
            VirtualKey.Enter => !shift && !ctrl && Block.Type != BlockType.Code,
            VirtualKey.Back => caret == 0 && SelectionLength == 0,
            VirtualKey.Delete => text.Length == 0,
            _ => false,
        };
        if (addsOrRemovesBlock && TooFastToDraw(e.KeyStatus.WasKeyDown, e.Key == VirtualKey.Enter && text.Length == 0)) { e.Handled = true; return; }

        switch (e.Key)
        {
            case VirtualKey.Enter when Block.Type == BlockType.Math && !shift:
                // Enter finishes the equation; Shift+Enter adds a line.
                _host.LeaveBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Escape when Block.Type == BlockType.Math:
                _host.LeaveBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Enter when ctrl && Block.Type == BlockType.Checklist:
                SetChecked(!Block.Checked);
                ApplyStyle();
                e.Handled = true;
                break;

            case VirtualKey.Enter when shift && Block.Type is not (BlockType.Heading1 or BlockType.Heading2 or BlockType.Heading3 or BlockType.Title or BlockType.Subtitle):
            case VirtualKey.Enter when Block.Type == BlockType.Code && !ctrl:
                // A line break inside the block (Enter in code, Shift+Enter elsewhere).
                Doc.Selection.TypeText("\v");
                e.Handled = true;
                break;

            case VirtualKey.Enter:
                if (Block.IsList && text.Length == 0)
                {
                    // Enter on an empty list item ends the list.
                    if (Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                    else _host.ChangeType(this, BlockType.Paragraph);
                    e.Handled = true;
                    return;
                }
                _host.SplitBlock(this, caret, SelectionEnd);
                e.Handled = true;
                break;

            case VirtualKey.Back when caret == 0 && SelectionLength == 0:
                if (Block.IsList && Block.Indent > 0) { Block.Indent--; _host.ChangeType(this, Block.Type); }
                else if (Block.Type != BlockType.Paragraph) _host.ChangeType(this, BlockType.Paragraph);
                else _host.MergeWithPrevious(this);
                e.Handled = true;
                break;

            case VirtualKey.Delete when caret == text.Length && SelectionLength == 0 && text.Length == 0:
                _host.DeleteBlock(this);
                e.Handled = true;
                break;

            case VirtualKey.Tab when Block.IsList:
                Indent(shift ? -1 : 1);
                e.Handled = true;
                break;

            case VirtualKey.Tab when Block.Type == BlockType.Code && !ctrl && !alt:
                // Tab indents code (Shift+Tab outdents) instead of moving focus to the language picker.
                IndentCode(shift);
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

    /// <summary>Indents or outdents a list item.</summary>
    public void Indent(int delta)
    {
        if (!Block.IsList) return;
        Block.Indent = Math.Clamp(Block.Indent + delta, 0, 6);
        _host.ChangeType(this, Block.Type);
        _host.FormatChanged(this);
    }

    /// <summary>Tab / Shift+Tab in a code block: spaces at the caret, or indent / outdent the selected lines.</summary>
    private void IndentCode(bool outdent)
    {
        var result = CodeIndent.Apply(Block.Text, SelectionStart, SelectionEnd, outdent);
        if (result.Edits.Count == 0) return;
        Doc.BeginUndoGroup();
        try
        {
            foreach (var edit in result.Edits)
                Doc.GetRange(edit.Position, edit.Position + edit.Remove).SetText(TextSetOptions.None, edit.Insert);
        }
        finally { Doc.EndUndoGroup(); }
        Doc.Selection.SetRange(result.SelectionStart, result.SelectionEnd);
        SyncFromEditor();
        _lastText = Block.Text;
        Changed();
    }

    private bool IsOnFirstLine()
    {
        if (Block.Text.Length == 0 || SelectionStart == 0) return true;
        try
        {
            var r = Doc.Selection.GetClone();
            r.Collapse(true);
            r.StartOf(TextRangeUnit.Line, false);
            return r.StartPosition <= 0;
        }
        catch { return false; }
    }

    private bool IsOnLastLine()
    {
        var len = Block.Text.Length;
        if (len == 0 || SelectionStart >= len) return true;
        try
        {
            var r = Doc.Selection.GetClone();
            r.Collapse(true);
            r.EndOf(TextRangeUnit.Line, false);
            return r.EndPosition >= len;
        }
        catch { return false; }
    }
}
