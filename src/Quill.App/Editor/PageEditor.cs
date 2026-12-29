using System.Numerics;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Quill.App.Controls;
using Quill.App.Ink;
using Quill.App.Onboarding;
using Quill.Core.Export;
using Quill.Core.Ink;
using Quill.Core.Model;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace Quill.App.Editor;

/// <summary>
/// The page editor: title, ink toolbar and a vertical stream of blocks.
///
/// Input model:
///  * Keyboard types into the focused text block.
///  * Mouse and touch scroll and select (unless "Draw with mouse &amp; touch" is on).
///  * The pen always inks. When the pen hovers over the page a transparent input layer switches on and takes
///    the pen's input; pen down on a drawing area writes there, pen down on text opens a new drawing area right
///    below that block (or, with "Write over text" on, writes on top of the text as an annotation).
///  * The pen's eraser end erases, and holding the barrel button lassoes.
/// </summary>
public sealed class PageEditor : Grid, IBlockHost
{
    private enum Gesture { None, Stroke, Shape, Erase, Lasso, MoveSelection, Resize, Rotate, BlockDrag, AreaEdge, PageSize }

    private readonly ScrollViewer _scroll;
    private readonly Grid _column;
    private readonly TextBox _pageTitle;
    /// <summary>The title and date at the top left, shown instead of the ones on the page (see <see cref="HeaderInCorner"/>).</summary>
    private readonly CornerHeader _corner;
    /// <summary>The title that is showing: on the page, or at the top left.</summary>
    private TextBox _title => HeaderInCorner ? _corner.TitleBox : _pageTitle;
    /// <summary>Page view: the sheets of paper behind the column (see <see cref="PlaceSheets"/>).</summary>
    private readonly Canvas _sheets;
    /// <summary>
    /// Page view: where the note comes apart into sheets. Ink, the pen and the blocks' slots all use "flow" coordinates,
    /// the column as it would be without the gaps (null: there are none), so ink is stored the same as pageless.
    /// </summary>
    private PageGaps? _gaps;
    /// <summary>The sheets moved while the pen was down: place them when it lifts.</summary>
    private bool _sheetsWaiting;
    /// <summary>
    /// The page the live stroke or shape started on in page view (-1: none), how far down it can go, and how much
    /// lower than the flow that page is on screen. The stroke never leaves its page.
    /// </summary>
    private int _strokePage = -1;
    private double _strokeTop, _strokeEnd, _strokeShift;
    private bool _paged;
    // See-through but not null: the wheel, a touchpad or a finger only reaches the page where it has a background, and
    // drawing areas and blank space have nothing else there to take them.
    private readonly Brush _pagelessBackground = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    private readonly BlockStack _blocksPanel;
    /// <summary>Never shown: measures the title's text (see <see cref="FitTitleWidth"/>).</summary>
    private readonly TextBlock _titleSizer = new() { FontSize = TitleFontSize, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private const double TitleFontSize = 34;
    private readonly Button _pageEditButton, _cornerEditButton;
    private readonly Grid _titleRow;
    private bool _editingTitle;
    private string _titleBeforeEdit = "";
    private readonly TextBlock _dateLine;
    private readonly Border _bottomSpacer;
    private readonly CanvasVirtualControl _overlay;
    // Invisible touch targets over shapes, the selection frame and its handles (see SyncTouchTargets).
    private readonly Canvas _shapeTargets = new() { Background = null };
    private readonly Canvas _handleTargets = new() { Background = null };
    private readonly List<Border> _handleBorders = new();
    private readonly Border _frameTarget = NewTouchTarget();

    // Dragging a block by its grip: the block being moved, where it would land, and the line that marks the spot.
    private readonly Border _dropLine = new()
    {
        Height = 3, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        Background = Palette.Get("AccentFillColorDefaultBrush"),
    };
    private IBlockView? _dragView;
    private int _dropIndex = -1;
    // The pen's version of the same (it reaches grips through the input layer).
    private IBlockView? _penGripView;
    private Point _penGripStart;
    private bool _penGripMoved;
    private int _shapeTargetsKey;
    /// <summary>
    /// The overlay reaches this far past the column on each side, so ink there still shows. Writing over text can use
    /// the full width of the window, up to this far out (so pages look the same on every screen and zoom).
    /// </summary>
    private const double OverlayBleed = 400;

    // Write-over-text ink follows the blocks it was written over (see TextInkAnchors and ReconcileInk).
    private readonly TextInkAnchors _inkAnchors = new();
    /// <summary>Blocks being deleted on purpose: their write-over ink leaves with them (and comes back on undo).</summary>
    private readonly HashSet<string> _deletingBlocks = new();
    private readonly DispatcherQueueTimer _reconcileTimer;
    private bool _reconcileForce;
    /// <summary>The run of blocks (indices) outlined while writing over text, or null.</summary>
    private (int First, int Last)? _inkBorder;
    private readonly DispatcherQueueTimer _inkBorderTimer;
    // Dragging a group of blocks joined by writing over text: all of them move together.
    private List<IBlockView>? _dragGroup;
    // Writing areas (blocks with writing over them, and what they're joined to): a grip each, always showing, that
    // drags the whole area; an outline that only shows while the pointer is over the area; and its top and bottom
    // edges, which drag to take in more blocks or fewer (snapping to block edges).
    private readonly Canvas _areaLayer = new() { Background = null };
    private readonly Dictionary<IBlockView, BlockHandle> _areaGrips = new();
    private readonly AreaEdgeTarget _topEdgeTarget, _bottomEdgeTarget;
    private (int First, int Last)? _hoverArea;
    /// <summary>Which edge of the hovered area the pointer is on: 0 none, 1 top, 2 bottom.</summary>
    private int _hoverEdge;
    private sealed record EdgeDrag(int First, int Last, bool Top, List<int> Stops, int Target);
    private EdgeDrag? _edgeDrag;
    /// <summary>Bumped on every edit, so the cached list of writing areas is worked out again.</summary>
    private int _areaVersion;
    private (int Version, int Ink, int Blocks, List<(int First, int Last)> Areas)? _areaCache;
    // Dashed dividers where a PDF export of this page starts a new page (see UpdatePageDividers).
    private readonly Canvas _dividerLayer = new() { IsHitTestVisible = false };
    private readonly DispatcherQueueTimer _dividerTimer;
    private List<(IBlockView View, int Char, double InkY)>? _pageBreaks;
    /// <summary>Where the dividers are (column coordinates), or null while they're off.</summary>
    private List<double>? _dividerYs;
    /// <summary>Page view: where each sheet after the first one starts (column coordinates), for the page number at the bottom.</summary>
    private List<double> _pageStarts = new();
    private readonly List<(Microsoft.UI.Xaml.Shapes.Line Line, Border Label)> _dividers = new();
    /// <summary>The part of the page the window shows, left to right (column coordinates), that the dividers were last fitted to.</summary>
    private (double Left, double Right) _dividerSpan;
    private bool _dividersShown, _dividersRunning, _dividersStale, _dividersQueued;
    private double _wheelTarget = double.NaN;
    /// <summary>Where an animated zoom is heading (NaN when idle), so quick wheel notches build on each other.</summary>
    private double _zoomTarget = double.NaN, _zoomTargetH, _zoomTargetV;
    private readonly Grid _inputLayer;
    private readonly InkToolbar _toolbar;
    private readonly ContentControl _focusSink = new()
    {
        IsTabStop = true, Width = 0, Height = 0, UseSystemFocusVisuals = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly FormatBar _formatBar;
    private readonly Grid _scrollContent;
    private readonly Grid _emptyState;
    private readonly DispatcherQueueTimer _saveTimer;
    private readonly DispatcherQueueTimer _previewTimer;
    private readonly DispatcherQueueTimer _inkLayoutTimer;
    private int _previewRunning;
    private readonly DispatcherQueueTimer _recognizeTimer;
    private readonly HashSet<Block> _recognizeQueue = new();
    private readonly List<IBlockView> _views = new();

    private Page? _page;
    private bool _dirty;
    private int _edits; // counts changes, so a save knows whether there were more while it was writing
    private PendingSave? _saving;

    /// <summary>A save going on in the background. The page counts as unsaved (<see cref="_dirty"/>) until it's done.</summary>
    private sealed record PendingSave(Page Page, Page Copy, int Edits, CancellationTokenSource Hurry, Task<bool> Work);
    private bool _loading;
    private IBlockView? _focused;

    // Gesture state (column coordinates)
    private Gesture _gesture;
    private uint _pointerId;
    private readonly List<StrokePoint> _live = new();
    private Stroke? _liveStroke;
    private StrokePoint _shapeStart;
    private Point _lastPoint;
    private float _moveDx, _moveDy;
    private readonly List<(List<Stroke> Owner, Stroke Stroke, int Index, InkBlockView? View)> _erased = new();
    private ShapeKind _shapeKind;
    private bool _rectSelect;
    private bool _liveAdaptive = true;
    private bool _scrollLocked;

    // A shape or line just drawn is selected with handles only: drag a handle to resize it, or keep drawing anywhere.
    private bool _freshShape;
    private const int LineEndHandle = 100; // _resizeHandle values 100/101: dragging a line's first/last point

    // Resize handles on the selection
    private (float X, float Y) _rotateCenter;
    private float _rotateStartAngle, _rotateBaseAngle;
    // How far the current selection has been turned: its frame and handles turn with it.
    private float _selAngle;
    /// <summary>When a finger or mouse last grabbed or let go of the selection (see BlockFocused).</summary>
    private long _selectionTouchedAt;
    /// <summary>The finger whose tap outside the selection is deselecting it (see TryTouchSelect).</summary>
    private uint? _dismissPointer;
    private int _resizeHandle;
    private (float X, float Y) _resizeAnchor, _resizeGrab;
    private Dictionary<object, (float X, float Y)> _resizeOffsets = new();
    private List<(List<Stroke> Owner, Stroke Stroke, List<StrokePoint> Points, float Width, InkBlockView? View)> _resizeSnapshot = new();

    // Lasso selection
    private readonly List<(List<Stroke> Owner, Stroke Stroke, InkBlockView? View)> _selection = new();
    private static List<Stroke>? _inkClipboard;

    public InkToolState Tools { get; }
    public UndoStack Undo { get; } = new();
    public Page? Page => _page;

    /// <summary>True if the open page has edits that aren't saved yet.</summary>
    public bool IsDirty => _dirty;

    public event Action<Page>? TitleChanged;

    /// <summary>Another page was opened (or closed), or <see cref="PagePosition"/> may have changed.</summary>
    public event Action? PageInfoChanged;
    /// <summary>The formatting bar's image button: the window shows a file picker and calls <see cref="InsertImageFileAsync"/>.</summary>
    public event Action<string, InfoBarSeverity>? Message;

    public PageEditor(InkToolState tools)
    {
        Tools = tools;
        Background = Palette.PageBackground; // near-white paper in light mode, Mica in dark mode
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Transparent text boxes: the page itself is the "paper".
        foreach (var key in new[]
        {
            "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
            "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused",
        })
            Resources[key] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        // The ink toolbar floats over the page (added to the viewport below, above the input layer).
        _toolbar = new InkToolbar(Tools, Undo, BuildMoreMenu());
        _toolbar.PointerEntered += (_, _) => IsPointerOnBar = true;
        _toolbar.PointerExited += (_, _) => IsPointerOnBar = false;
        _toolbar.AddDrawingAreaRequested += () => InsertInkBlock();
        _toolbar.AddDividerRequested += () => InsertBlock(BlockType.Divider);
        _toolbar.ImportPdfRequested += () => _ = ImportPdfIntoPageAsync();
        _toolbar.ImportMarkdownRequested += () => _ = ImportMarkdownIntoPageAsync();
        _toolbar.InsertImageRequested += () => _ = InsertImageFromPickerAsync();
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // no stray "Ctrl+Z" tooltip over the page

        var viewport = new Grid();
        SetRow(viewport, 1);
        Children.Add(viewport);

        // Text formatting sits in a fixed bar above the page, so it never overlaps the floating ink toolbar
        // (which lives inside the viewport, even when docked to the top).
        _formatBar = new FormatBar(this);
        Children.Add(_formatBar);
        _cornerEditButton = TitleEditButton();
        _corner = new CornerHeader(_cornerEditButton);
        Children.Add(_corner);
        _formatBar.ToolsWidthChanged += FitCornerHeader;
        SizeChanged += (_, _) => FitCornerHeader();
        // The formatting bar hides while the pen is in use; typing brings it back.
        // Tool shortcut keys (Q, T, ...) aren't typing, so they leave it hidden.
        AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => { if (ToolShortcuts.IsTyping(XamlRoot)) _formatBar.SetHiddenForPen(false); }), true);
        // Ctrl+= and Ctrl+- while typing: the text box would take them (Ctrl+= is subscript in a RichEditBox) before the
        // zoom accelerators see them, so zoom here, on the way down to the text box. Ctrl+Shift+= stays superscript.
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (_page is null || (int)e.Key is not (187 or 189)) return;
            var ks = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread;
            if (!ks(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                || ks(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                || ks(VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
            if (FocusManager.GetFocusedElement(XamlRoot) is not (RichEditBox or TextBox)) return; // the accelerators handle the rest
            ZoomBy((int)e.Key == 187 ? 1.25 : 1 / 1.25);
            e.Handled = true;
        }), true);

        // The title is read-only until its pencil button is pressed. Selecting it used to look like selecting body text,
        // but the formatting bar never applies to the title, which confused people.
        _pageTitle = new TextBox
        {
            FontSize = TitleFontSize,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(32, 8, 4, 0),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = PageLayout.ContentWidth - 48,
        };
        _pageTitle.TextChanging += (_, _) => FitTitleWidth();
        WireTitle(_pageTitle);
        WireTitle(_corner.TitleBox);
        _titleSizer.FontFamily = _pageTitle.FontFamily;
        FitTitleWidth();
        _pageEditButton = TitleEditButton();

        _titleRow = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        _titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _titleRow.Children.Add(_pageTitle);
        _titleRow.Children.Add(_pageEditButton); Grid.SetColumn(_pageEditButton, 1);
        _pageEditButton.HorizontalAlignment = HorizontalAlignment.Left;

        _dateLine = new TextBlock { Margin = new Thickness(32, 0, 0, 16), Foreground = Palette.TextSecondary, FontSize = 12 };
        _blocksPanel = new BlockStack();
        // Any change in the blocks' layout (typing, a block growing, blocks moved or deleted) moves the write-over ink.
        _blocksPanel.LayoutUpdated += (_, _) =>
        {
            if (_blocksMoved) { _blocksMoved = false; _blockPlaces = null; }
            ReconcileInk();
        };
        _blocksPanel.SizeChanged += (_, _) => { _blockPlaces = null; QueuePlaceDividers(); };
        _bottomSpacer = new Border { Height = SpacerHeight, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        _bottomSpacer.Tapped += (_, _) => FocusEndOfPage();

        _column = new Grid { Width = PageLayout.ContentWidth, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 12, 0, 0) };
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _column.Children.Add(_titleRow);
        _column.Children.Add(_dateLine); SetRow(_dateLine, 1);
        _column.Children.Add(_blocksPanel); SetRow(_blocksPanel, 2);
        _column.Children.Add(_bottomSpacer); SetRow(_bottomSpacer, 3);
        _titleRow.SizeChanged += (_, _) => PlaceColumn(); // a longer title takes more lines
        _dateLine.SizeChanged += (_, _) => PlaceColumn();
        _column.SizeChanged += (_, _) => { _overlay?.Invalidate(); _blockPlaces = null; if (_paged) QueuePlaceDividers(); PageInfoChanged?.Invoke(); };
        // A finger or mouse on the selection can also focus the text box under it, and the ScrollViewer then
        // scrolls that box into view: the page jumped mid-resize. Ignore those requests around a selection drag.
        _column.BringIntoViewRequested += (_, a) =>
        {
            if (_gesture is Gesture.Resize or Gesture.Rotate or Gesture.MoveSelection || _dismissPointer is not null
                || Environment.TickCount64 - _selectionTouchedAt < 600)
                a.Handled = true;
        };

        // Centred (but at least viewport-wide) so that when zoomed out below 100% the page shrinks into the middle
        // instead of hugging the left edge.
        _sheets = new Canvas
        {
            Width = PageLayout.SheetWidth, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _scrollContent = new Grid
        {
            Children = { _sheets, _column }, Padding = new Thickness(16, 0, 16, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        };
        _scroll = new ScrollViewer
        {
            Content = _scrollContent,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto,
            // Pinch (touch / precision touchpad) and Ctrl+wheel zoom the whole page: text, ink and PDF pages.
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = MinZoom,
            MaxZoomFactor = MaxZoom,
        };
        AutomationProperties.SetAutomationId(_scroll, "PageScroll");
        _scroll.Background = _pagelessBackground;
        _scroll.ViewChanged += (_, e) =>
        {
            PageInfoChanged?.Invoke();
            WakePagePill(settled: !e.IsIntermediate);
            FitDividersToWindow();
            if (!e.IsIntermediate) { OnZoomSettled(); _wheelTarget = double.NaN; _zoomTarget = double.NaN; }
        };
        _scroll.RegisterPropertyChangedCallback(ScrollViewer.ViewportWidthProperty,
            (_, _) => { _scrollContent.MinWidth = Math.Max(0, _scroll.ViewportWidth); QueuePlaceDividers(); });
        // Ctrl+wheel with a mouse or touchpad: the ScrollViewer's built-in wheel zoom doesn't keep the point under the
        // pointer still, so take it over (the content sees the wheel before the ScrollViewer does).
        // handledEventsToo: a text box's own scroller may already have marked the wheel handled.
        _scrollContent.AddHandler(PointerWheelChangedEvent,
            new PointerEventHandler((_, e) => { if (TryWheelZoom(e)) e.Handled = true; }), true);
        viewport.Children.Add(_scroll);

        // Pen detection: watch every pointer event (even ones text boxes already handled).
        _scroll.AddHandler(PointerMovedEvent, new PointerEventHandler(OnPagePointer), true);
        _scroll.AddHandler(PointerEnteredEvent, new PointerEventHandler(OnPagePointer), true);
        _scroll.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => UpdateInkHover(null)), true);
        _scroll.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPagePointerPressed), true);
        // When a deselecting finger lifts, the text box under it takes focus: keep the page still for a moment.
        PointerEventHandler endDismiss = (_, e) =>
        {
            if (_dismissPointer != e.Pointer.PointerId) return;
            _dismissPointer = null;
            _selectionTouchedAt = Environment.TickCount64;
        };
        _scroll.AddHandler(PointerReleasedEvent, endDismiss, true);
        _scroll.AddHandler(PointerCanceledEvent, endDismiss, true);
        _scroll.AddHandler(PointerCaptureLostEvent, endDismiss, true);

        // The overlay (ink on top of text, live strokes, selection frames) lives inside the scrolled content, so it
        // moves with the page on the compositor. Redrawing a fixed viewport-sized canvas on every scroll event
        // always ran a frame behind and made the ink jitter.
        _overlay = new CanvasVirtualControl
        {
            IsHitTestVisible = false,
            Margin = new Thickness(-OverlayBleed, 0, -OverlayBleed, 0),
        };
        _overlay.RegionsInvalidated += OnOverlayRegions;
        // Over the blocks (a divider can cross a drawing area) but under ink written over text.
        Canvas.SetZIndex(_dividerLayer, 9);
        _column.Children.Add(_dividerLayer);
        SetRowSpan(_dividerLayer, 4);
        Canvas.SetZIndex(_overlay, 10);
        _column.Children.Add(_overlay);
        SetRowSpan(_overlay, 4);

        // A finger on a shape or a handle used to start the ScrollViewer's own panning before our press handler
        // could stop it: the page jumped and the shape didn't move, and handles only worked with a pen or mouse.
        // These targets sit over shapes, the selection frame and each handle, and opt out of system manipulation,
        // so a touch that starts on one never pans and reaches TryTouchSelect instead.
        Canvas.SetZIndex(_shapeTargets, 11);
        _column.Children.Add(_shapeTargets);
        SetRowSpan(_shapeTargets, 4);
        Canvas.SetZIndex(_handleTargets, 12);
        _column.Children.Add(_handleTargets);
        SetRowSpan(_handleTargets, 4);
        Canvas.SetZIndex(_areaLayer, 12);
        _column.Children.Add(_areaLayer);
        SetRowSpan(_areaLayer, 4);
        _topEdgeTarget = new AreaEdgeTarget(this, top: true);
        _bottomEdgeTarget = new AreaEdgeTarget(this, top: false);
        _areaLayer.Children.Add(_topEdgeTarget);
        _areaLayer.Children.Add(_bottomEdgeTarget);
        Canvas.SetZIndex(_dropLine, 13);
        _column.Children.Add(_dropLine);
        SetRowSpan(_dropLine, 4);
        _frameTarget.CornerRadius = new CornerRadius(0);
        _frameTarget.Visibility = Visibility.Collapsed;
        _handleTargets.Children.Add(_frameTarget);

        _inputLayer = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsHitTestVisible = false };
        _inputLayer.PointerPressed += (_, e) => BeginInput(e);
        _inputLayer.PointerMoved += (_, e) =>
        {
            if (_gesture == Gesture.None) UpdateInkHover(HoverPoint(e.GetCurrentPoint(_column)));
            ContinueInput(e);
        };
        _inputLayer.PointerReleased += (_, e) => EndInput(e);
        _inputLayer.PointerCanceled += (_, e) => EndInput(e);
        _inputLayer.PointerCaptureLost += (_, e) => EndInput(e);
        _inputLayer.PointerExited += (_, e) =>
        {
            if (_gesture == Gesture.None && e.Pointer.PointerDeviceType == PointerDeviceType.Pen) SetInputLayer(false);
            UpdateInkHover(null);
        };
        _inputLayer.PointerWheelChanged += (_, e) =>
        {
            if (TryWheelZoom(e)) { e.Handled = true; return; }
            var delta = e.GetCurrentPoint(_inputLayer).Properties.MouseWheelDelta;
            // Scroll smoothly like the ScrollViewer itself would; successive notches add to the running target.
            var props = e.GetCurrentPoint(_inputLayer).Properties;
            var from = double.IsNaN(_wheelTarget) ? _scroll.VerticalOffset : _wheelTarget;
            if (props.IsHorizontalMouseWheel)
                _scroll.ChangeView(_scroll.HorizontalOffset + delta, null, null, false);
            else
            {
                _wheelTarget = Math.Clamp(from - delta, 0, _scroll.ScrollableHeight);
                _scroll.ChangeView(null, _wheelTarget, null, false);
            }
            e.Handled = true;
        };
        viewport.Children.Add(_inputLayer);

        viewport.Children.Add(BuildPagePill());
        viewport.SizeChanged += (_, _) => PlacePagePill();
        _toolbar.SizeChanged += (_, _) => PlacePagePill();
        PageInfoChanged += UpdatePagePill;

        viewport.Children.Add(_toolbar);
        viewport.Children.Add(_focusSink);

        _emptyState = new Grid
        {
            Background = Palette.Get("SolidBackgroundFillColorBaseBrush"),
            Children =
            {
                new TextBlock
                {
                    Text = "Pick a page on the left, or create one.",
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.TextSecondary, FontSize = 16,
                },
            },
        };
        SetRowSpan(_emptyState, 2);
        Children.Add(_emptyState);

        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _pillTimer = dq.CreateTimer();
        _pillTimer.IsRepeating = false;
        _pillTimer.Tick += (_, _) => RestPagePill();

        _saveTimer = dq.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(700);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SaveInBackground();

        // The Explorer preview picture is drawn in the background once writing pauses, never during a save.
        _previewTimer = dq.CreateTimer();
        _previewTimer.Interval = TimeSpan.FromSeconds(3);
        _previewTimer.IsRepeating = false;
        _previewTimer.Tick += (_, _) => RefreshPreviewsInBackground();

        // Pages with write-over-text ink record where their blocks sit once the page has been laid out, so pages
        // written before exports knew about that ink get placed right in PDFs from then on (see SaveInkLayout).
        _inkLayoutTimer = dq.CreateTimer();
        _inkLayoutTimer.Interval = TimeSpan.FromSeconds(1.5);
        _inkLayoutTimer.IsRepeating = false;
        _inkLayoutTimer.Tick += (_, _) => SaveInkLayout();

        // The outline around the text being written over stays a moment after the pen lifts.
        _inkBorderTimer = dq.CreateTimer();
        _inkBorderTimer.Interval = TimeSpan.FromMilliseconds(900);
        _inkBorderTimer.IsRepeating = false;
        _inkBorderTimer.Tick += (_, _) => { if (_dragGroup is null && _gesture == Gesture.None) SetInkBorder(null); };

        _reconcileTimer = dq.CreateTimer();
        _reconcileTimer.Interval = TimeSpan.FromMilliseconds(30);
        _reconcileTimer.IsRepeating = false;
        _reconcileTimer.Tick += (_, _) => { var force = _reconcileForce; _reconcileForce = false; ReconcileInk(force); };

        _recognizeTimer = dq.CreateTimer();
        _recognizeTimer.Interval = TimeSpan.FromSeconds(2.5);
        _recognizeTimer.IsRepeating = false;
        _recognizeTimer.Tick += async (_, _) => await RecognizeQueuedAsync();

        // Working out the page breaks lays out the whole note, so edits are gathered up for a moment first.
        _dividerTimer = dq.CreateTimer();
        _dividerTimer.Interval = TimeSpan.FromMilliseconds(400);
        _dividerTimer.IsRepeating = false;
        _dividerTimer.Tick += (_, _) => UpdatePageDividers();

        ApplyHeaderPlace();
        Tools.Changed += OnToolsChanged;
        OnToolsChanged();
        ActualThemeChanged += (_, _) => ApplyInkTheme();
        Loaded += (_, _) => ApplyInkTheme();

        AddAccelerator(VirtualKey.Z, VirtualKeyModifiers.Control, () => Undo.Undo());
        Undo.Unfinished = CancelPageResize;
        AddAccelerator(VirtualKey.Y, VirtualKeyModifiers.Control, () => Undo.Redo());
        AddAccelerator(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => Undo.Redo());
        AddAccelerator(VirtualKey.Delete, VirtualKeyModifiers.None, DeleteSelection, onlyWithSelection: true);
        AddAccelerator(VirtualKey.Escape, VirtualKeyModifiers.None, () => { if (_pageResize is not null) CancelPageResize(); else ClearSelection(); }, onlyWithSelection: true);
        AddAccelerator(VirtualKey.C, VirtualKeyModifiers.Control, CopySelection, onlyWithSelection: true);
        AddAccelerator(VirtualKey.X, VirtualKeyModifiers.Control, () => { CopySelection(); DeleteSelection(); }, onlyWithSelection: true);
        AddAccelerator(VirtualKey.V, VirtualKeyModifiers.Control, () => _ = PasteAsync());
        AddZoomAccelerator((VirtualKey)187, () => ZoomBy(1.25));   // Ctrl+= / Ctrl++
        AddZoomAccelerator(VirtualKey.Add, () => ZoomBy(1.25));
        AddZoomAccelerator((VirtualKey)189, () => ZoomBy(1 / 1.25)); // Ctrl+-
        AddZoomAccelerator(VirtualKey.Subtract, () => ZoomBy(1 / 1.25));
        AddZoomAccelerator(VirtualKey.Number0, () => ZoomTo(1));
        AddZoomAccelerator(VirtualKey.NumberPad0, () => ZoomTo(1));
        AddToolShortcuts();

        // Text selected across blocks: a drag that started in a text box goes on into the blocks it reaches, and
        // any other press drops the selection. Handled events too: the text boxes handle the pointer themselves.
        AddHandler(PointerMovedEvent, new PointerEventHandler((_, e) => ContinueTextDrag(e)), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndTextDrag()), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndTextDrag()), true);
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { if (_dragText is null) ClearTextSelection(); }), true);

        Unloaded += (_, _) => _overlay.RemoveFromVisualTree();
    }

    // =====================================================================================  page number and zoom pill

    private const double PillRestingOpacity = 0.4;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _pillTimer;
    private Grid _pagePill = null!;
    private Border _pillBackground = null!;
    private TextBlock _pillPage = null!;
    private StackPanel _pillZoom = null!; // the zoom level and the line after it
    private Button _pillZoomButton = null!;
    private static readonly TimeSpan PillIdle = TimeSpan.FromSeconds(2);
    private (double H, double V, float Zoom) _pillView = (0, 0, 1);
    private long _pillMovedAt, _pillZoomTextAt;
    private bool _pillAwake;

    /// <summary>
    /// The pill at the bottom right: "Page 2 out of 5" all the time, with the zoom level before it while scrolling or
    /// zooming. The pen and touch go through everything but the zoom button, so the pill never blocks writing.
    /// </summary>
    private Grid BuildPagePill()
    {
        _pillBackground = new Border
        {
            Background = Palette.Get("AcrylicInAppFillColorDefaultBrush"),
            BorderBrush = Palette.Get("SurfaceStrokeColorFlyoutBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(15),
            IsHitTestVisible = false,
            Opacity = PillRestingOpacity,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) },
        };
        _pillZoomButton = new Button
        {
            Content = "100%",
            FontSize = 12,
            Height = 24, MinWidth = 44,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(3, 0, 3, 0),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            AllowFocusOnInteraction = false, // resetting the zoom keeps the caret where it was
        };
        ToolTipService.SetToolTip(_pillZoomButton, "Reset zoom (Ctrl+0)");
        AutomationProperties.SetAutomationId(_pillZoomButton, "ZoomPill");
        _pillZoomButton.Click += (_, _) => ZoomTo(1);
        _pillZoom = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Visibility = Visibility.Collapsed,
            Children =
            {
                _pillZoomButton,
                new Border { Width = 1, Height = 14, Background = Palette.Get("DividerStrokeColorDefaultBrush"), IsHitTestVisible = false },
            },
        };
        _pillPage = new TextBlock
        {
            FontSize = 12,
            Foreground = Palette.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
            IsHitTestVisible = false,
        };
        AutomationProperties.SetAutomationId(_pillPage, "PagePosition");
        _pagePill = new Grid
        {
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed,
            Children =
            {
                _pillBackground,
                // The zoom level comes first, so the page number stays still when it comes and goes.
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _pillZoom, _pillPage } },
            },
        };
        PlacePagePill();
        return _pagePill;
    }

    /// <summary>Bottom right, or above the pen toolbar when that's at the bottom and reaches into the corner.</summary>
    private void PlacePagePill()
    {
        const double right = 24, widest = 220; // the pill with its zoom level, so it doesn't jump when that shows
        var bottom = 20.0;
        if (Tools.ToolbarDock == ToolbarDock.Bottom && _toolbar.Parent is FrameworkElement host
            && (host.ActualWidth + _toolbar.ActualWidth) / 2 > host.ActualWidth - right - widest)
            bottom = 18 + _toolbar.ActualHeight + 8; // 18: the docked toolbar's own margin
        var margin = new Thickness(0, 0, right, bottom);
        if (_pagePill.Margin != margin) _pagePill.Margin = margin;
    }

    private void UpdatePagePill()
    {
        _pagePill.Visibility = _page is null ? Visibility.Collapsed : Visibility.Visible;
        if (_page is null) return;
        var (n, count) = PagePosition;
        var text = $"Page {n} out of {count}";
        if (_pillPage.Text != text) _pillPage.Text = text;
    }

    /// <summary>Scrolled or zoomed: shows the zoom level and a solid background until things have been still for a moment.</summary>
    private void WakePagePill(bool settled)
    {
        // ViewChanged also comes when only the page's length changed, such as while typing.
        var view = (_scroll.HorizontalOffset, _scroll.VerticalOffset, _scroll.ZoomFactor);
        var now = Environment.TickCount64;
        if (view != _pillView)
        {
            _pillView = view;
            _pillMovedAt = now;
            // Only on the first move: this runs for every frame of a scroll.
            if (!_pillAwake)
            {
                _pillAwake = true;
                _pillZoom.Visibility = Visibility.Visible;
                _pillBackground.Opacity = 1;
                _pillTimer.Interval = PillIdle;
                _pillTimer.Start();
            }
        }
        // New text lays out the window again, which is too much work for every frame of a fast zoom.
        if (!settled && now - _pillZoomTextAt < 150) return;
        var zoom = $"{Math.Round(_scroll.ZoomFactor * 100)}%";
        if (_pillZoomButton.Content as string == zoom) return;
        _pillZoomTextAt = now;
        _pillZoomButton.Content = zoom;
    }

    private void RestPagePill()
    {
        // It moved since the timer started: wait for the rest. And not while the zoom button is about to be used.
        var left = PillIdle - TimeSpan.FromMilliseconds(Environment.TickCount64 - _pillMovedAt);
        var inUse = _pillZoomButton.IsPointerOver || _pillZoomButton.FocusState == FocusState.Keyboard;
        if (inUse || left > TimeSpan.FromMilliseconds(20))
        {
            _pillTimer.Interval = inUse ? PillIdle : left;
            _pillTimer.Start();
            return;
        }
        _pillAwake = false;
        _pillZoom.Visibility = Visibility.Collapsed;
        _pillBackground.Opacity = PillRestingOpacity;
    }

    // =====================================================================================  zoom

    private const float MinZoom = 0.5f;
    private const float MaxZoom = 4f;

    public float ZoomFactor => _scroll.ZoomFactor;

    private void AddZoomAccelerator(VirtualKey key, Action action)
    {
        // Works even while typing in a text box (unlike the ink shortcuts).
        var acc = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
        acc.Invoked += (_, args) => { if (_page is null) return; action(); args.Handled = true; };
        KeyboardAccelerators.Add(acc);
    }

    /// <summary>Ctrl+wheel zooms in or out around the mouse pointer. Returns false (doing nothing) without Ctrl.</summary>
    private bool TryWheelZoom(PointerRoutedEventArgs e)
    {
        if (_page is null || !e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) return false;
        var point = e.GetCurrentPoint(_scroll);
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0) return true;
        // A mouse notch is 120; touchpads send smaller steps, so scale to keep their zoom smooth.
        ZoomBy(Math.Pow(1.1, delta / 120.0), point.Position);
        return true;
    }

    /// <summary>Zooms by <paramref name="factor"/>, keeping the point <paramref name="anchor"/> (viewport coordinates; default: centre) still.</summary>
    public void ZoomBy(double factor, Point? anchor = null)
        => ZoomTo((double.IsNaN(_zoomTarget) ? _scroll.ZoomFactor : _zoomTarget) * factor, anchor);

    public void ZoomTo(double zoom, Point? anchor = null)
    {
        // Build on an animation that's still running, so fast wheel notches don't lose ground or drift.
        var animating = !double.IsNaN(_zoomTarget);
        var z = animating ? _zoomTarget : _scroll.ZoomFactor;
        var h0 = animating ? _zoomTargetH : _scroll.HorizontalOffset;
        var v0 = animating ? _zoomTargetV : _scroll.VerticalOffset;
        var nz = (float)Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(nz - 1) < 0.03) nz = 1; // snap to 100%
        double vw = _scroll.ViewportWidth, vh = _scroll.ViewportHeight;
        var a = anchor ?? new Point(vw / 2, vh / 2);
        double cw = _scrollContent.ActualWidth, ch = _scrollContent.ActualHeight;
        // Content narrower than the viewport is centred, which shifts it right by this much.
        double Shift(double zf) => Math.Max(0, (vw - cw * zf) / 2);
        // The content point under the anchor now, then the offsets that put it under the anchor at the new zoom.
        var cx = (h0 + a.X - Shift(z)) / z;
        var cy = (v0 + a.Y) / z;
        var h = Math.Clamp(cx * nz + Shift(nz) - a.X, 0, Math.Max(0, cw * nz - vw));
        var v = Math.Clamp(cy * nz - a.Y, 0, Math.Max(0, ch * nz - vh));
        if (nz == _scroll.ZoomFactor && !animating) { _scroll.ChangeView(h, v, null, false); return; }
        _zoomTarget = nz; _zoomTargetH = h; _zoomTargetV = v;
        if (!_scroll.ChangeView(h, v, nz, false)) _zoomTarget = double.NaN;
    }

    private void OnZoomSettled()
    {
        var z = _scroll.ZoomFactor;
        UpdateInkResolution();
        SyncTouchTargets(); // the grab size is in screen pixels
        // The text editor can redraw some text at another size after a zoom; put the saved sizes back.
        // (ViewChanged also settles after plain scrolling: only do this when the zoom changed.)
        if (Math.Abs(z - _sizesFixedAtZoom) > 0.001f)
        {
            _sizesFixedAtZoom = z;
            foreach (var v in _views.OfType<TextBlockView>()) v.FixDisplayedSizes();
        }
    }

    private float _sizesFixedAtZoom = 1f;

    /// <summary>
    /// Win2D canvases don't re-rasterise when a ScrollViewer zooms, so ink would look blurry. Render the drawing
    /// areas that are on screen at the zoomed resolution (others stay at 1x to keep memory in check).
    /// </summary>
    private void UpdateInkResolution()
    {
        var z = _scroll.ZoomFactor;
        var viewport = new Rect(0, 0, _scroll.ActualWidth, _scroll.ActualHeight);
        try
        {
            var overlayScale = Math.Clamp(z, 1f, 4f);
            if (Math.Abs(_overlay.DpiScale - overlayScale) > 0.01f) _overlay.DpiScale = overlayScale;
        }
        catch (Exception ex) { App.Log("Overlay DpiScale failed: " + ex.Message); }
        foreach (var v in _views.OfType<InkBlockView>())
        {
            var scale = 1f;
            if (z > 1.01f)
            {
                try
                {
                    var r = v.TransformToVisual(_scroll).TransformBounds(new Rect(0, 0, v.ActualWidth, v.ActualHeight));
                    r.Intersect(viewport);
                    if (!r.IsEmpty && r.Width > 0 && r.Height > 0) scale = z;
                }
                catch { /* not in the tree yet */ }
            }
            v.SetResolutionScale(scale);
        }
    }

    private void OnToolsChanged()
    {
        SetInputLayer(Tools.DrawWithMouseAndTouch);
        // Leave room so the floating toolbar doesn't sit on top of the page's first lines.
        _scrollContent.Padding = Tools.ToolbarDock switch
        {
            ToolbarDock.Top => new Thickness(16, 64, 16, 0),
            ToolbarDock.Left => new Thickness(80, 0, 16, 0),
            ToolbarDock.Right => new Thickness(16, 0, 80, 0),
            _ => new Thickness(16, 0, 16, 0),
        };
        QueuePlaceDividers(); // the labels keep clear of a toolbar docked on the right
        PlacePagePill();
        SyncPageDividers();
    }

    /// <summary>
    /// The page breaks are worked out when the dividers are switched on, and always in page view, which starts a new
    /// sheet of paper at each instead of drawing a line.
    /// </summary>
    private void SyncPageDividers(bool update = true)
    {
        var want = Tools.ShowPageDividers || _paged;
        if (_dividersShown == want) return;
        _dividersShown = want;
        if (update) UpdatePageDividers();
    }

    /// <summary>Dark mode shows dark ink inverted (stored colours, and so exports, stay as written).</summary>
    private void ApplyInkTheme()
    {
        InkRenderer.DarkMode = ActualTheme == ElementTheme.Dark;
        foreach (var v in _views.OfType<InkBlockView>()) v.Redraw();
        _overlay.Invalidate();
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers mods, Action action, bool onlyWithSelection = false)
    {
        var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
        acc.Invoked += (_, args) =>
        {
            if (Visibility != Visibility.Visible) { args.Handled = false; return; } // Home or the explorer is showing
            // Let text boxes keep their own undo/copy/paste.
            if (FocusManager.GetFocusedElement(XamlRoot) is TextBox or RichEditBox) { args.Handled = false; return; }
            if (onlyWithSelection && _selection.Count == 0 && !(key == VirtualKey.Escape && _pageResize is not null)) { args.Handled = false; return; }
            action();
            args.Handled = true;
        };
        KeyboardAccelerators.Add(acc);
    }

    // =====================================================================================  single-key tool shortcuts

    /// <summary>Q pen, H highlighter, E eraser, L line, T shape, S select, 1-3 sizes, W write over text, ? help.</summary>
    private void AddToolShortcuts()
    {
        AddToolKey(VirtualKey.Q, () => Tools.SetTool(InkTool.Pen));
        AddToolKey(VirtualKey.H, () => Tools.SetTool(InkTool.Highlighter));
        AddToolKey(VirtualKey.E, () => Tools.SetTool(InkTool.Eraser));
        AddToolKey(VirtualKey.L, () => Tools.SetTool(InkTool.Line));
        // Pressing T again steps through the shapes, S again flips between lasso and rectangle select.
        AddToolKey(VirtualKey.T, () =>
        {
            if (Tools.Tool != InkTool.Shape) { Tools.SetTool(InkTool.Shape); return; }
            Tools.SetShape(Tools.Shape switch
            {
                ShapeKind.Rectangle => ShapeKind.Ellipse,
                ShapeKind.Ellipse => ShapeKind.Triangle,
                ShapeKind.Triangle => ShapeKind.Arrow,
                _ => ShapeKind.Rectangle,
            });
        });
        AddToolKey(VirtualKey.S, () =>
        {
            if (Tools.Tool != InkTool.Lasso) Tools.SetTool(InkTool.Lasso);
            else Tools.SetLassoMode(Tools.LassoMode == LassoMode.Freeform ? LassoMode.Rectangle : LassoMode.Freeform);
        });
        AddToolKey(VirtualKey.W, () =>
        {
            Tools.SetWriteOverText(!Tools.WriteOverText);
            Message?.Invoke(Tools.WriteOverText ? "Writing on top of text" : "Writing only in drawing areas", InfoBarSeverity.Informational);
        });
        foreach (var (key, index) in ToolShortcuts.SizeKeys)
            AddToolKey(key, () => SelectSize(index));
        AddToolKey((VirtualKey)191, () => _ = ShowShortcutsAsync(), VirtualKeyModifiers.Shift); // "?" (Shift + /)
        AddToolKey(VirtualKey.F1, () => _ = ShowShortcutsAsync());
    }

    private void SelectSize(int index)
    {
        switch (Tools.Tool)
        {
            case InkTool.Highlighter: Tools.SelectHighlighterSize(index); break;
            case InkTool.Eraser: Tools.SelectEraserSize(index); break;
            case InkTool.Lasso: return;
            default: Tools.SelectPenSize(index); break; // pen, line and shape all follow the pen size
        }
        string[] names = { "Fine", "Medium", "Bold" };
        Message?.Invoke($"{names[index]} size", InfoBarSeverity.Informational);
    }

    /// <summary>A shortcut that never fires while a text box has focus, so the key types as usual.</summary>
    private void AddToolKey(VirtualKey key, Action action, VirtualKeyModifiers mods = VirtualKeyModifiers.None)
    {
        var acc = new KeyboardAccelerator { Key = key, Modifiers = mods };
        acc.Invoked += (_, args) =>
        {
            if (_page is null || Visibility != Visibility.Visible || ToolShortcuts.IsTyping(XamlRoot)) { args.Handled = false; return; }
            action();
            args.Handled = true;
        };
        KeyboardAccelerators.Add(acc);
    }

    private bool _shortcutsOpen;

    private async Task ShowShortcutsAsync()
    {
        if (_shortcutsOpen || XamlRoot is null) return;
        _shortcutsOpen = true;
        try
        {
            var dlg = new ContentDialog
            {
                Title = "Keyboard shortcuts",
                Content = new ScrollViewer { Content = ToolShortcuts.Panel(), MaxHeight = 520 },
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
            };
            await Services.Dialogs.ShowOneAsync(dlg);
        }
        catch (Exception ex) { App.Log("Shortcuts dialog failed: " + ex.Message); }
        finally { _shortcutsOpen = false; }
    }

    // =====================================================================================  page loading / saving

    public void LoadPage(Page? page)
    {
        _inkLayoutTimer.Stop();
        CancelPageResize();
        SaveBeforeLeaving();
        RefreshPreviewsInBackground(); // the page being left
        ClearSelection();
        Undo.Clear();
        ClearTextSelection();
        _dragText = null;
        _lastJoin = null;
        _page = page;
        // The page's write-over ink matches the layout it was saved with; once this page is laid out, any difference
        // (text that wraps differently now, a block that changed size) moves the ink with its block.
        _inkAnchors.Reset(page is { Blocks.Count: > 0 } && page.Blocks.All(b => b.Layout is not null)
            ? page.Blocks.Select(b => new AnchorSlot(b.Id, b.Layout!.Value, b.Type != BlockType.Ink)).ToList()
            : null);
        _deletingBlocks.Clear();
        _inkBorder = null;
        _dragGroup = null;
        _hoverArea = null;
        _edgeDrag = null;
        _areaCache = null;
        _loading = true;
        _blocksPanel.Children.Clear();
        _views.Clear();
        _focused = null;
        _emptyState.Visibility = page is null ? Visibility.Visible : Visibility.Collapsed;
        if (page is not null)
        {
            EndTitleEdit(true);
            FollowHeaderChoice();
            _pageTitle.Text = _corner.TitleBox.Text = page.Title;
            _corner.SetTitle(page.Title);
            _dateLine.Text = page.CreatedAt.ToLocalTime().ToString("dddd, MMMM d, yyyy  h:mm tt");
            _corner.SetDate(_dateLine.Text);
            if (page.Blocks.Count == 0) page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Paragraph });
            foreach (var b in page.Blocks)
            {
                var v = CreateView(b);
                _views.Add(v);
                _blocksPanel.Children.Add(v.Element);
            }
            Renumber();
            _scroll.ChangeView(null, 0, null, true);
            if (page.Annotations.Count > 0) _inkLayoutTimer.Start();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateInkResolution);
        }
        _loading = false;
        _overlay.Invalidate();
        _formatBar.Update(null);
        ApplyPageLayout(updateDividers: false);
        ClearPageDividers();
        UpdatePageDividers();
        PageInfoChanged?.Invoke();
        // Again once the new blocks have been laid out, for the page count.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PageInfoChanged?.Invoke());
    }

    /// <summary>The page of the note that is on screen and how many there are (see <see cref="PageLayout.PageAt"/>).</summary>
    public (int Page, int Count) PagePosition
    {
        get
        {
            if (_blockPlaces is not { } blocks)
            {
                var top = _blocksPanel.ActualOffset.Y;
                _blockPlaces = blocks = _views.Select(v => (top + (double)v.Element.ActualOffset.Y, v.Element.ActualHeight,
                    v.Block is { Type: BlockType.Ink, ImagePath: not null })).ToList();
            }
            var zoom = Math.Max(0.01, _scroll.ZoomFactor);
            var scrolled = _scroll.ScrollableHeight > 0 ? _scroll.VerticalOffset / _scroll.ScrollableHeight : 0;
            return PageLayout.PageAt(blocks, _scroll.VerticalOffset / zoom - _column.ActualOffset.Y, _scroll.ViewportHeight / zoom, scrolled, _paged ? _pageStarts : _dividerYs);
        }
    }

    /// <summary>
    /// Where each block is, for <see cref="PagePosition"/>. Asking every block takes milliseconds on a long page, too
    /// much for every step of a scroll, so it's kept until the blocks' layout changes.
    /// </summary>
    private List<(double Top, double Height, bool IsPage)>? _blockPlaces;

    /// <summary>Blocks were added, removed or moved, and haven't been laid out since.</summary>
    private bool _blocksMoved;

    /// <summary>A new, untitled page opens with its title ready to type into.</summary>
    public void FocusTitleIfEmpty()
    {
        if (_page is not null && string.IsNullOrEmpty(_page.Title)) BeginTitleEdit();
    }

    private void BeginTitleEdit()
    {
        if (_page is null) return;
        if (!_editingTitle)
        {
            _titleBeforeEdit = _title.Text;
            _editingTitle = true;
            SetTitleLocked(false);
        }
        _title.Focus(FocusState.Programmatic);
        _title.SelectAll();
    }

    /// <summary>Locks the title again, keeping the typed name or (on Esc) putting the old one back.</summary>
    private void EndTitleEdit(bool keep)
    {
        if (!_editingTitle) return;
        _editingTitle = false;
        if (!keep && _title.Text != _titleBeforeEdit) _title.Text = _titleBeforeEdit;
        _title.Select(0, 0);
        SetTitleLocked(true);
    }

    private void CommitTitleIfUnfocused()
    {
        if (!_editingTitle || _title.FocusState != FocusState.Unfocused) return;
        if (_title.ContextFlyout?.IsOpen == true || _title.SelectionFlyout?.IsOpen == true) return;
        EndTitleEdit(true);
    }

    /// <summary>
    /// Makes the title box as wide as its text, so the pencil sits right after it. Left to size itself, a wrapping text
    /// box can keep the width of the title before it, squeezing a longer title into a narrow column.
    /// </summary>
    private void FitTitleWidth()
    {
        _titleSizer.Text = _pageTitle.Text.Length > 0 ? _pageTitle.Text : _pageTitle.PlaceholderText;
        _titleSizer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // A little over: a text box sets its text slightly wider than a TextBlock (3% was seen), and needs room for the caret.
        _pageTitle.Width = Math.Min(_pageTitle.MaxWidth, Math.Ceiling(_titleSizer.DesiredSize.Width * 1.05) + _pageTitle.Padding.Left + _pageTitle.Padding.Right + 12);
    }

    private void SetTitleLocked(bool locked)
    {
        foreach (var (box, button) in new[] { (_pageTitle, _pageEditButton), (_corner.TitleBox, _cornerEditButton) })
        {
            var off = locked || box != _title; // the one that isn't showing is always locked
            box.IsReadOnly = off;
            // Locked, the title can't be clicked into, selected or tabbed to; taps fall through to the row behind it.
            box.IsHitTestVisible = !off;
            box.IsTabStop = !off;
            ((Icon)button.Content).SetData(off ? IconPaths.Pencil : IconPaths.Check);
            ToolTipService.SetToolTip(button, off ? "Rename page" : "Done");
            AutomationProperties.SetName(button, off ? "Rename page" : "Done renaming");
        }
        _corner.SetEditing(!locked && HeaderInCorner);
    }

    /// <summary>What the title does wherever it shows.</summary>
    private void WireTitle(TextBox box)
    {
        box.PlaceholderText = "Untitled page";
        box.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        box.TextChanged += (_, _) =>
        {
            if (_loading || _page is null || box != _title || box.Text == _page.Title) return;
            _page.Title = box.Text;
            // The hidden title keeps up, so what's on the page stays where it is when the header moves.
            (HeaderInCorner ? _pageTitle : _corner.TitleBox).Text = box.Text;
            _corner.SetTitle(box.Text);
            MarkDirty();
            TitleChanged?.Invoke(_page);
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Enter or VirtualKey.Down)
            {
                EndTitleEdit(true);
                FocusNeighbour(null, 1, false);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape)
            {
                EndTitleEdit(false);
                _focusSink.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
        };
        // Leaving the title (tapping the page, the pen, another control) keeps the new name. The text box's own
        // menus take focus while open, so wait for them to close before deciding.
        box.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(CommitTitleIfUnfocused);
        if (box.ContextFlyout is { } menu) menu.Closed += (_, _) => CommitTitleIfUnfocused();
        if (box.SelectionFlyout is { } selectionMenu) selectionMenu.Closed += (_, _) => CommitTitleIfUnfocused();
    }

    /// <summary>The pencil beside the title, which starts and ends renaming.</summary>
    private Button TitleEditButton()
    {
        var button = new Button
        {
            Content = new Icon(IconPaths.Pencil, 16),
            Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4, 16, 0, 0),
            Opacity = 0.7,
            // Pressing it must not pull focus out of the title, or "Done" would first commit and then reopen editing.
            AllowFocusOnInteraction = false,
            IsTabStop = false,
        };
        button.Click += (_, _) =>
        {
            if (_editingTitle)
            {
                EndTitleEdit(true);
                _focusSink.Focus(FocusState.Programmatic);
            }
            else BeginTitleEdit();
        };
        return button;
    }

    // =====================================================================================  where the title and date show

    private const string HeaderSetting = "page.header";

    /// <summary>Pages without their own choice show the title and date at the top left (Settings → General).</summary>
    public static bool DefaultHeaderInCorner => App.Library.Store.GetSetting(HeaderSetting) == "corner";

    /// <summary>The open page's title and date show at the top left instead of on the page.</summary>
    public bool HeaderInCorner { get; private set; } = DefaultHeaderInCorner;

    public void SetDefaultHeaderInCorner(bool corner)
    {
        App.Library.Store.SetSetting(HeaderSetting, corner ? "corner" : "page");
        FollowHeaderChoice();
    }

    /// <summary>
    /// One page's own choice, from its … menu in the sidebar. Saved in its file, so it travels with the page,
    /// also when it's what the default is anyway: it then holds when the default changes.
    /// </summary>
    public void SetPageHeaderInCorner(string pageId, bool corner)
    {
        if (_page?.Id == pageId)
        {
            _page.HeaderInCorner = corner;
            MarkDirty();
            FollowHeaderChoice();
            PageInfoChanged?.Invoke(); // the window's title bar names the page only when the corner doesn't
        }
        else if (App.Library.Store.LoadPage(pageId) is { } page)
        {
            page.HeaderInCorner = corner;
            App.Library.Store.SavePage(page, touch: false, preview: false);
        }
    }

    /// <summary>Where a page shows its title and date, open or not.</summary>
    public bool IsHeaderInCorner(string pageId) =>
        (_page?.Id == pageId ? _page : App.Library.Store.LoadPage(pageId))?.HeaderInCorner ?? DefaultHeaderInCorner;

    private void FollowHeaderChoice()
    {
        var corner = _page?.HeaderInCorner ?? DefaultHeaderInCorner;
        if (HeaderInCorner == corner) return;
        EndTitleEdit(true);
        HeaderInCorner = corner;
        ApplyHeaderPlace();
    }

    private void ApplyHeaderPlace()
    {
        _corner.Visibility = HeaderInCorner ? Visibility.Visible : Visibility.Collapsed;
        // Only see-through: the title and date keep their room, which PlaceColumn then moves out of view.
        _titleRow.Opacity = _dateLine.Opacity = HeaderInCorner ? 0 : 1;
        _titleRow.IsHitTestVisible = !HeaderInCorner;
        // Screen readers and the UI stress tests (tests/Quill.StressTests), which look for the id, get the one that shows.
        foreach (var box in new[] { _pageTitle, _corner.TitleBox })
        {
            AutomationProperties.SetAutomationId(box, box == _title ? "PageTitle" : "");
            AutomationProperties.SetAccessibilityView(box, box == _title ? AccessibilityView.Content : AccessibilityView.Raw);
        }
        AutomationProperties.SetAccessibilityView(_pageEditButton, HeaderInCorner ? AccessibilityView.Raw : AccessibilityView.Content);
        AutomationProperties.SetAccessibilityView(_dateLine, HeaderInCorner ? AccessibilityView.Raw : AccessibilityView.Content);
        SetTitleLocked(true);
        _formatBar.SetClear(HeaderInCorner);
        RowDefinitions[0].MinHeight = HeaderInCorner ? CornerHeader.RowHeight : 0;
        FitCornerHeader();
        PlaceColumn();
        ColourTopRow();
    }

    /// <summary>With the title at the top left, nothing sets its row apart: it has the colour of what's below, also around paper sheets.</summary>
    private void ColourTopRow() => Background = HeaderInCorner && _paged ? Palette.Get("PageDesk") : Palette.PageBackground;

    /// <summary>
    /// Puts the column in the scrolled page: below the first sheet's margin in page view, and with the title and date at
    /// the top left, slid up until the first line is near the top. Everything keeps its place within the column, which
    /// is what ink over text is saved by, so that ink doesn't move when the title does.
    /// </summary>
    private void PlaceColumn()
    {
        var margin = _paged
            ? new Thickness(0, PageLayout.SheetGap + PageLayout.SheetMarginTop - HiddenTop, 0, PageLayout.SheetGap + PageLayout.SheetMarginBottom)
            : new Thickness(0, -HiddenTop, 0, 0);
        if (_column.Margin == margin) return;
        _column.Margin = margin;
        if (_paged) QueuePlaceDividers(); // the first sheet starts below what's hidden, not behind it
    }

    /// <summary>How much of the column's top is out of view: the title and date, when they show at the top left instead.</summary>
    private double HiddenTop
    {
        get
        {
            const double above = 12; // kept above the first line, besides the column's own padding
            return HeaderInCorner ? Math.Max(0, _titleRow.ActualHeight + _dateLine.ActualHeight + _dateLine.Margin.Bottom - above) : 0;
        }
    }

    /// <summary>Gives the header at the top left its room, moving the formatting tools over, or below it when the window is narrow.</summary>
    private void FitCornerHeader()
    {
        var (left, above) = HeaderInCorner ? _corner.FitAround(_formatBar.ToolsWidth, ActualWidth - Padding.Left) : (0, 0);
        _formatBar.SetReserved(left, above);
    }

    public void MarkDirty()
    {
        _areaVersion++;
        if (_loading || _batching || _page is null) return;
        _dirty = true;
        _edits++;
        _saveTimer.Stop();
        _saveTimer.Start();
        if (_dividersShown && !_dividerTimer.IsRunning) _dividerTimer.Start();
    }

    /// <summary>
    /// Writes a copy of the page on a background thread, so writing goes on while it's saved. For the saves nothing waits
    /// for; everything else (switching pages, exporting, closing) uses <see cref="Save"/>.
    /// </summary>
    private void SaveInBackground()
    {
        _saveTimer.Stop();
        if (!_dirty || _page is null) return;
        if (_saving is not null) { _saveTimer.Start(); return; } // one at a time, so an older copy never lands last
        try
        {
            SyncBlockOrder();
            RecordInkLayout();
            var store = App.Library.Store;
            var copy = _page.Snapshot();
            var hurry = new CancellationTokenSource();
            var pending = _saving = new PendingSave(_page, copy, _edits, hurry, Task.Run(() => store.SaveSnapshot(copy, hurry.Token)));
            _ = FinishLaterAsync(pending);
        }
        catch (Exception ex) { SaveFailed(ex); }
    }

    private async Task FinishLaterAsync(PendingSave pending)
    {
        try { await pending.Work; } catch { /* FinishSave reports it */ }
        FinishSave(pending);
    }

    /// <summary>Takes in the result of a background save, once.</summary>
    private void FinishSave(PendingSave pending)
    {
        if (!ReferenceEquals(_saving, pending)) return;
        _saving = null;
        pending.Page.UpdatedAt = pending.Copy.UpdatedAt;
        pending.Page.Preview = pending.Copy.Preview;
        if (pending.Work.Exception is { } error)
        {
            if (!pending.Hurry.IsCancellationRequested) SaveFailed(error.InnerException ?? error); // else Save tries again now
            return;
        }
        if (!pending.Work.Result) return; // the page is gone from the library: the next look at the folder deals with it
        if (_edits == pending.Edits) _dirty = false;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// <summary>Like <see cref="Save"/>, without holding up the window. Changes made meanwhile are saved a moment later.</summary>
    public async Task SaveAsync()
    {
        SaveInBackground();
        if (_saving is { } pending) await FinishLaterAsync(pending);
    }

    private void SaveFailed(Exception ex)
    {
        App.Log("Save failed: " + ex);
        Message?.Invoke("Couldn't save: " + ex.Message, InfoBarSeverity.Error);
    }

    /// <summary>Writes pending changes to the database now, after any save still going on in the background.</summary>
    /// <remarks>
    /// Saves skip drawing the Explorer preview picture (a Skia render and PNG encode that used to run on the UI thread
    /// every time you paused writing); it is drawn in the background a few seconds later instead.
    /// </remarks>
    public void Save()
    {
        _saveTimer.Stop();
        if (_saving is { } pending)
        {
            pending.Hurry.Cancel(); // no waiting for a locked file twice
            try { pending.Work.Wait(); } catch (AggregateException) { /* saved again below */ }
            FinishSave(pending);
        }
        if (!_dirty || _page is null) return;
        try
        {
            SyncBlockOrder();
            RecordInkLayout();
            App.Library.Store.SavePage(_page, touch: true, preview: false);
            _dirty = false;
            _previewTimer.Stop();
            _previewTimer.Start();
        }
        catch (Exception ex) { SaveFailed(ex); }
    }

    /// <summary>
    /// Saves a page that's about to be closed. If that fails (its file is locked by another app), the edits would go with
    /// it, so they're kept as a page of their own.
    /// </summary>
    private void SaveBeforeLeaving()
    {
        Save();
        if (!_dirty || _page is null) return;
        _dirty = false;
        try
        {
            var kept = App.Library.Store.KeepUnsaved(_page, System.IO.Path.Combine(App.Library.DataPath, "unsaved"));
            App.Log($"A page couldn't be saved; its latest version was kept in {kept}");
            Message?.Invoke($"Couldn't save \"{_page.Title}\". Your latest version was kept as \"{System.IO.Path.GetFileNameWithoutExtension(kept)}\", in {System.IO.Path.GetDirectoryName(kept)}.",
                InfoBarSeverity.Warning);
        }
        catch (Exception ex) { App.Log("Unsaved changes couldn't be kept: " + ex); }
    }

    /// <summary>
    /// Saves pending changes, plus where each block sits on a page with write-over-text ink if that has changed,
    /// without touching the page's modified time. Exports call this first so the ink lands over the right text.
    /// </summary>
    public void SaveInkLayout()
    {
        _inkLayoutTimer.Stop();
        if (_page is null) return;
        if (_dirty) { Save(); return; }
        if (!RecordInkLayout()) return;
        try
        {
            SyncBlockOrder();
            App.Library.Store.SavePage(_page, touch: false, preview: false);
            _previewTimer.Stop();
            _previewTimer.Start();
        }
        catch (Exception ex) { App.Log("Ink layout not saved: " + ex.Message); }
    }

    /// <summary>
    /// Stores each block's slot in the column (<see cref="Block.Layout"/>) on pages with write-over-text ink, which is
    /// kept in column coordinates; PDF export and the Explorer preview use it to put that ink over the same blocks.
    /// The ink is brought in line with the layout first, so the two always match in the file.
    /// Returns true if anything changed. Does nothing until every block has been laid out.
    /// </summary>
    private bool RecordInkLayout()
    {
        ReconcileInk();
        if (_page is null || _page.Annotations.Count == 0 || _views.Count == 0) return false;
        // The layout the ink was last brought in line with (not a fresher one it hasn't followed yet), so that when
        // the page is opened again the ink moves by exactly what changed since.
        if (_inkAnchors.Layout is not { } layout) return false;
        var slots = new Dictionary<string, EditorSlot>();
        foreach (var a in layout) slots[a.Id] = a.Slot;
        var changed = false;
        foreach (var v in _views)
        {
            var block = v.Block;
            if (!slots.TryGetValue(block.Id, out var slot)) continue;
            if (block.Layout is { } old && Math.Abs(old.Top - slot.Top) < 0.5 && Math.Abs(old.Height - slot.Height) < 0.5) continue;
            block.Layout = slot;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Where each block sits in the column: its slot (margins included), stacked from the top of the blocks panel.
    /// Layout positions, not animated ones, so a block easing into place doesn't drag ink along mid-animation.
    /// Null until every block has been laid out.
    /// </summary>
    private List<AnchorSlot>? CurrentSlots()
    {
        if (_views.Count == 0 || !_blocksPanel.IsLoaded) return null;
        double top;
        try { top = _blocksPanel.TransformToVisual(_column).TransformPoint(new Point(0, 0)).Y; }
        catch { return null; }
        var slots = new List<AnchorSlot>(_views.Count);
        foreach (var v in _views)
        {
            var el = v.Element;
            if (!el.IsLoaded) return null;
            var m = el.Margin;
            var h = el.Visibility == Visibility.Visible ? FlowHeight(v) + m.Top + m.Bottom : 0;
            slots.Add(new AnchorSlot(v.Block.Id, new EditorSlot(top, h), v is not InkBlockView));
            top += h;
        }
        return slots;
    }

    /// <summary>
    /// Moves write-over-text ink with the blocks it was written over, after anything changed their layout. Ink on
    /// blocks deleted on purpose (<see cref="_deletingBlocks"/>) is set aside, and comes back if the block does.
    /// </summary>
    /// <param name="force">Also when the page has no such ink yet, so the next stroke starts from the current layout.</param>
    private void ReconcileInk(bool force = false)
    {
        if (_page is null || _loading) return;
        if (!force && _page.Annotations.Count == 0 && !_inkAnchors.HasDetached && _inkAnchors.Layout is not null)
        {
            _deletingBlocks.Clear();
            return;
        }
        if (CurrentSlots() is not { } slots)
        {
            // Some block isn't laid out yet (just inserted): try again once it is. After a moment, not straight away:
            // asking over and over kept the UI thread busy, and layout had to wait for it.
            _reconcileForce |= force;
            if (!_reconcileTimer.IsRunning) _reconcileTimer.Start();
            return;
        }
        var layoutChanged = !TextInkAnchors.SameLayout(_inkAnchors.Layout, slots);
        if (!layoutChanged && _deletingBlocks.Count == 0) return;
        var moved = _inkAnchors.Update(_page.Annotations, slots, _deletingBlocks);
        _deletingBlocks.Clear();
        if (moved && _selection.Any(x => ReferenceEquals(x.Owner, _page.Annotations))) ClearSelection();
        // The outline and the areas' grips follow the blocks too (they're placed when the overlay redraws).
        if (moved || _inkBorder is not null || _hoverArea is not null || _areaGrips.Count > 0) _overlay.Invalidate();
    }

    /// <summary>Ties write-over strokes that were just drawn, moved or resized to the block under them now.</summary>
    private void RelocateInk(IEnumerable<(List<Stroke> Owner, Stroke Stroke)> strokes)
    {
        if (_page is null) return;
        var anns = _page.Annotations;
        _inkAnchors.Relocate(strokes.Where(x => ReferenceEquals(x.Owner, anns)).Select(x => x.Stroke));
    }

    /// <summary>Draws the preview pictures of pages saved since their last one, on a background thread.</summary>
    public void RefreshPreviewsInBackground()
    {
        var store = App.Library.Store;
        if (store.StalePreviews().Count == 0) return;
        if (Interlocked.Exchange(ref _previewRunning, 1) == 1) { _previewTimer.Start(); return; } // one run at a time
        _ = Task.Run(() =>
        {
            try { foreach (var id in store.StalePreviews()) store.RefreshPreview(id); }
            catch (Exception ex) { App.Log("Page preview not refreshed: " + ex.Message); }
            finally { Volatile.Write(ref _previewRunning, 0); }
        });
    }

    /// <summary>Room the pen bar takes along the left edge while it is docked there, from the page's inset; otherwise 0.</summary>
    public double LeftBarWidth => Tools.ToolbarDock == ToolbarDock.Left ? InkToolbar.LeftMargin + _toolbar.ActualWidth : 0;

    /// <summary>The pointer is on the pen bar.</summary>
    public bool IsPointerOnBar { get; private set; }

    /// <summary>Moves a pen bar docked on the left aside, without moving the page.</summary>
    public void ShiftLeftBar(double shift, bool slide) => _toolbar.ShiftFromLeft(shift, slide);

    /// <summary>The page itself, without the bars around it, which stay put when another page slides in.</summary>
    public FrameworkElement PageView => _scroll;

    // ------------------------------------------------------------------ what the tour points at (see TourOverlay)

    /// <summary>The pen bar.</summary>
    public InkToolbar PenBar => _toolbar;

    /// <summary>Scrolls to the page's first writing area, or without one to the end, where the pen would open one.</summary>
    public void ShowWritingArea()
    {
        if (_views.OfType<InkBlockView>().FirstOrDefault() is { } area)
            area.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 1 });
        else _scroll.ChangeView(null, _scroll.ScrollableHeight, null, true);
    }

    public void ScrollToTop() => _scroll.ChangeView(null, 0, null, true);

    /// <summary>The page's first writing area, or the blank space where the pen would open one.</summary>
    public Rect? WritingAreaBounds(UIElement relativeTo)
    {
        if (_views.OfType<InkBlockView>().FirstOrDefault() is { } area) return OnScreen(TourOverlay.BoundsOf(area, relativeTo), relativeTo);
        if (_views.Count == 0 || TourOverlay.BoundsOf(_views[^1].Element, relativeTo) is not { } last) return null;
        return OnScreen(new Rect(last.X, last.Bottom + 12, last.Width, 180 * ZoomFactor), relativeTo);
    }

    /// <summary>The page's first line of text.</summary>
    public Rect? FirstTextBounds(UIElement relativeTo) =>
        OnScreen(TourOverlay.BoundsOf(_views.OfType<TextBlockView>().FirstOrDefault(), relativeTo), relativeTo);

    /// <summary>The strip left of the page's blocks, where their grips are.</summary>
    public Rect? GripsBounds(UIElement relativeTo)
    {
        if (_views.Count == 0 || TourOverlay.BoundsOf(_views[0].Element, relativeTo) is not { } first
            || TourOverlay.BoundsOf(_views[^1].Element, relativeTo) is not { } last) return null;
        var width = 30 * ZoomFactor;
        return OnScreen(new Rect(first.X - width - 2, first.Y, width, Math.Max(28, last.Bottom - first.Y)), relativeTo);
    }

    private Rect? OnScreen(Rect? part, UIElement relativeTo)
    {
        if (part is not { } r || TourOverlay.BoundsOf(_scroll, relativeTo) is not { } page) return null;
        r.Intersect(page);
        return r.IsEmpty ? null : r;
    }

    /// <summary>
    /// Keeps the page clear of what floats over the window's left edge. The paper and the formatting bar's band still
    /// run underneath to the edge.
    /// </summary>
    public void SetLeftInset(double inset)
    {
        Padding = new Thickness(inset, 0, 0, 0);
        _formatBar.Margin = _emptyState.Margin = new Thickness(-inset, 0, 0, 0);
        _formatBar.SetLeftInset(inset);
        FitCornerHeader();
        _emptyState.Padding = new Thickness(inset, 0, 0, 0);
    }

    /// <summary>For closing the app: saves, then stops everything that would touch the library later.</summary>
    public void Shutdown()
    {
        CancelPageResize();
        FocusedText?.CatchUp(); // the last letters, typed just before closing
        SaveBeforeLeaving();
        FlushPreview();
        foreach (var t in new[] { _saveTimer, _inkLayoutTimer, _recognizeTimer, _reconcileTimer, _inkBorderTimer, _dividerTimer }) t.Stop();
        _recognizeQueue.Clear();
    }

    /// <summary>Draws any out-of-date preview pictures now. For closing the app, when a background run might not finish.</summary>
    public void FlushPreview()
    {
        _previewTimer.Stop();
        try { foreach (var id in App.Library.Store.StalePreviews()) App.Library.Store.RefreshPreview(id); }
        catch (Exception ex) { App.Log("Page preview not refreshed: " + ex.Message); }
    }

    private void SyncBlockOrder()
    {
        if (_page is null) return;
        _page.Blocks.Clear();
        _page.Blocks.AddRange(_views.Select(v => v.Block));
    }

    private IBlockView CreateView(Block b) => b.Type switch
    {
        BlockType.Ink => NewInkView(b),
        BlockType.Image => new ImageBlockView(b, this),
        BlockType.Divider => new DividerBlockView(b, this),
        _ => new TextBlockView(b, this),
    };

    private InkBlockView NewInkView(Block b)
    {
        var v = new InkBlockView(b, this);
        v.ClearRequested += ClearInk;
        v.TrimRequested += TrimInk;
        v.DeleteRequested += DeleteInk;
        v.SelectAllRequested += SelectAllIn;
        v.CombineRequested += CombineWithAbove;
        v.ExpandRequested += ExpandInk;
        v.AddPageRequested += AddPdfPage;
        v.ResizeRequested += BeginPageResize;
        v.ResizeEnded += (_, pages) => { if (pages is { } all) ApplyPageResize(all); else CancelPageResize(); };
        v.ExportPdfRequested += (view, choose) => _ = ExportPdfPagesAsync(view, choose);
        v.ExportRequested += (view, format) => _ = ExportInkImageAsync(view, format);
        return v;
    }

    private void DeleteInk(InkBlockView ink)
    {
        var i = IndexOf(ink);
        if (i < 0) return;
        ClearSelection();
        var block = ink.Block;
        DeleteBlockWithInk(ink);
        Undo.Push(() => InsertBlockAt(Math.Min(i, _views.Count), block),
                  () => { if (ViewFor(block) is { } v) DeleteBlockWithInk(v); });
        FocusInk();
    }

    /// <summary>
    /// Moves keyboard focus off any text box after an ink action, so the next Ctrl+Z undoes that action
    /// (with a text box focused, Ctrl+Z belongs to the text box's own undo).
    /// </summary>
    private void FocusInk() => _focusSink.Focus(FocusState.Programmatic);

    /// <summary>Two drawing areas in a row can't merge without a PDF page behind either of them.</summary>
    private static bool CanCombine(IBlockView above, IBlockView below) =>
        above is InkBlockView { Block.ImagePath: null } && below is InkBlockView { Block.ImagePath: null };

    private void UpdateCombineBars()
    {
        for (int i = 0; i < _views.Count; i++)
            if (_views[i] is InkBlockView ink) ink.ShowCombineBar(i > 0 && CanCombine(_views[i - 1], ink));
    }

    /// <summary>Moves this drawing area's ink to the bottom of the one above it and removes this one.</summary>
    private void CombineWithAbove(InkBlockView lower)
    {
        var i = IndexOf(lower);
        if (i <= 0 || !CanCombine(_views[i - 1], lower)) return;
        ClearSelection();
        var upperBlock = _views[i - 1].Block;
        var lowerBlock = lower.Block;
        var oldHeight = upperBlock.Height;
        var dy = (float)oldHeight;
        var moved = lowerBlock.Strokes.ToList(); // the lower block keeps its list, so undo can put it back

        void Apply()
        {
            if (ViewFor(upperBlock) is not InkBlockView up || ViewFor(lowerBlock) is not { } low) return;
            foreach (var st in moved) InkGeometry.Translate(st, 0, dy);
            upperBlock.Strokes.AddRange(moved);
            up.SetHeight(oldHeight + lowerBlock.Height);
            RemoveBlock(low);
            up.Redraw();
            QueueRecognition(upperBlock);
            MarkDirty();
        }
        void Revert()
        {
            if (ViewFor(upperBlock) is not InkBlockView up) return;
            foreach (var st in moved) { upperBlock.Strokes.Remove(st); InkGeometry.Translate(st, 0, -dy); }
            up.SetHeight(oldHeight);
            up.Redraw();
            InsertBlockAt(IndexOf(up) + 1, lowerBlock);
            MarkDirty();
        }
        Apply();
        Undo.Push(Revert, Apply);
        FocusInk();
    }

    /// <summary>The + under a drawing area: more room below the writing.</summary>
    private void ExpandInk(InkBlockView ink)
    {
        var block = ink.Block;
        var oldH = block.Height;
        var newH = Math.Max(oldH, ink.FlowHeight) + InkBlockView.ExpandStep;
        void Set(double h) { if (ViewFor(block) is InkBlockView v) v.SetHeight(h); MarkDirty(); }
        Set(newH);
        Undo.Push(() => Set(oldH), () => Set(newH));
        FocusInk();
    }

    /// <summary>
    /// Saves the PDF page behind a drawing area as a PDF with the writing on it; with <paramref name="choose"/>, you
    /// first pick which of the pages that were imported together with it.
    /// </summary>
    private async Task ExportPdfPagesAsync(InkBlockView ink, bool choose)
    {
        if (_page is not { } page || App.Window is null) return;
        try
        {
            SaveInkLayout();
            // A copy, so writing on while the file is being made can't get in its way.
            var copy = new Page
            {
                Id = page.Id, Title = page.Title,
                Blocks = _views.Select(v => v.Block.Clone(newId: false)).ToList(),
                Annotations = page.Annotations.Select(s => s.Clone()).ToList(),
            };
            var clicked = copy.Blocks.First(b => b.Id == ink.Block.Id);
            var group = Core.Import.PdfGroups.SameImport(copy.Blocks, clicked);
            var source = string.IsNullOrWhiteSpace(clicked.PdfName) ? page.DisplayTitle : clicked.PdfName;
            // The PDF's own page numbers, or 1, 2, 3… for pages imported before those were kept.
            // Blank pages added in between have none (-1).
            var legacy = 0;
            var numbers = group.Select(b => b.PdfBlank ? -1 : b.PdfPath is null ? legacy++ : b.PdfPage).ToList();
            IReadOnlyList<int> picked = [group.IndexOf(clicked)];
            if (choose)
            {
                if (await Services.PdfPagePicker.PickForExportAsync(source, group, numbers, picked[0], XamlRoot) is not { } chosen) return;
                picked = chosen;
            }
            var which = Core.Import.PageRanges.Format(picked.Select(i => numbers[i]).Where(n => n >= 0));
            var name = which.Length == 0 ? $"{source} added page" : picked.Count == 1 ? $"{source} page {which}" : which.Length <= 40 ? $"{source} pages {which}" : $"{source} pages";
            var file = await new Services.Dialogs(App.Window).PickSaveFileAsync(MarkdownExporter.SafeFileName(name), "PDF document", ".pdf");
            if (file is null) return;
            Message?.Invoke("Exporting PDF…", InfoBarSeverity.Informational);
            await Task.Run(() => new PdfExporter(App.Library).ExportPdfPages(copy, picked.Select(i => group[i]).ToList(), file, name));
            Message?.Invoke($"Saved {Path.GetFileName(file)}.", InfoBarSeverity.Success);
            // UI tests (QUILL_UI_TEST=1) check the file instead: a PDF viewer opening would take the focus.
            if (Environment.GetEnvironmentVariable("QUILL_UI_TEST") != "1")
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = file, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log("PDF page export failed: " + ex);
            Message?.Invoke("PDF export failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    // =====================================================================================  resizing and adding PDF pages

    private const double SpacerHeight = 420;

    /// <summary>Room below the last block: in page view, the rest of the last sheet of paper.</summary>
    private double RestingSpacer => _paged ? _gaps?.Blank(_gaps.LastPage) ?? PageLayout.LetterHeight / 2 : SpacerHeight;

    /// <summary>The PDF page showing its corner button. Its new size isn't final until one of the Apply buttons is pressed.</summary>
    private PdfPageResize? _pageResize;
    /// <summary>Where the corner button was grabbed, and the page's width and height then.</summary>
    private (Point From, double Width, double Height)? _pageSizeDrag;

    private void BeginPageResize(InkBlockView view)
    {
        CancelPageResize();
        ClearSelection();
        if (NewPageResize(view.Block) is not { } resize) return;
        _pageResize = resize;
        view.BeginResizeMode(PdfPagesWith(view.Block).Count > 1);
        FocusInk();
    }

    /// <summary>The blocks of the PDF pages that came in with this one (itself included).</summary>
    private List<Block> PdfPagesWith(Block block) => Core.Import.PdfGroups.SameImport(_views.Select(v => v.Block).ToList(), block);

    private bool OnPageSizeHandle(Point p) =>
        _pageResize is { } m && ViewFor(m.Block) is InkBlockView { SizeHandle: { ActualWidth: > 0 } h } && BoundsInColumn(h).Contains(p);

    /// <summary>
    /// A drawing area's top left corner in the column, by the layout the write-over ink matches now: the blocks may not
    /// have been laid out again yet after the last change.
    /// </summary>
    private (float X, float Y) AreaOrigin(InkBlockView view)
    {
        foreach (var a in _inkAnchors.Layout ?? [])
            if (a.Id == view.Block.Id) return ((float)view.Margin.Left, (float)(a.Slot.Top + view.Margin.Top));
        var r = BoundsInColumn(view);
        return ((float)r.Left, (float)r.Top);
    }

    /// <summary>Takes note of a PDF page's size and the ink on it, ready to resize.</summary>
    private PdfPageResize? NewPageResize(Block block)
    {
        if (_page is null || ViewFor(block) is not InkBlockView view || PdfPageSize.Height(block) <= 0) return null;
        ReconcileInk();
        var (x, y) = AreaOrigin(view);
        var paper = new RectF(x + (float)PdfPageSize.Left(block), y, (float)PdfPageSize.Width(block), (float)PdfPageSize.Height(block));
        return new PdfPageResize(block, _page.Annotations.Where(s => InkGeometry.IsMostlyInside(s, paper)), x, y);
    }

    /// <summary>Shows a PDF page <paramref name="width"/> DIPs wide, or as it was before the resize when null.</summary>
    private void SetPageWidth(PdfPageResize resize, double? width)
    {
        if (ViewFor(resize.Block) is not InkBlockView view) return;
        ReconcileInk();
        var (x, y) = AreaOrigin(view);
        if (width is { } w) resize.Apply(w, x, y);
        else resize.Revert(x, y);
        view.ApplyPageSize();
        _overlay.Invalidate();
    }

    public void BeginPageSizeDrag(PointerRoutedEventArgs e) => BeginPageSizeDrag(e.GetCurrentPoint(_column).Position);

    private void BeginPageSizeDrag(Point at)
    {
        if (_pageResize is { } m) _pageSizeDrag = (at, PdfPageSize.Width(m.Block), PdfPageSize.Height(m.Block));
    }

    public void ContinuePageSizeDrag(PointerRoutedEventArgs e) => ContinuePageSizeDrag(e.GetCurrentPoint(_column).Position);

    private void ContinuePageSizeDrag(Point at)
    {
        if (_pageResize is not { } m || _pageSizeDrag is not { } d) return;
        // The page stays centered, so its corner moves half as far sideways as its width changes. The proportions stay
        // too: follow whichever direction the pointer went furthest in.
        double dx = 2 * (at.X - d.From.X) / d.Width, dy = (at.Y - d.From.Y) / d.Height;
        SetPageWidth(m, d.Width * (1 + (Math.Abs(dx) >= Math.Abs(dy) ? dx : dy)));
        // Keep the note as long as it was while the page shrinks: near its end it would otherwise scroll up under the
        // pointer, which would shrink the page further.
        _bottomSpacer.Height = RestingSpacer + Math.Max(0, d.Height - PdfPageSize.Height(m.Block));
    }

    public void EndPageSizeDrag()
    {
        if (_pageSizeDrag is null) return;
        _pageSizeDrag = null;
        _bottomSpacer.Height = RestingSpacer;
    }

    /// <summary>Keeps the new size, on this page or on every page of its PDF. One undo step.</summary>
    private void ApplyPageResize(bool all)
    {
        if (EndPageResizeMode() is not { } resize) return;
        var width = PdfPageSize.Width(resize.Block);
        var pages = new List<PdfPageResize>();
        if (Math.Abs(width - resize.StartWidth) >= 0.5) pages.Add(resize);
        else SetPageWidth(resize, null);
        if (all)
            pages.AddRange(PdfPagesWith(resize.Block)
                .Where(b => b.Id != resize.Block.Id && Math.Abs(PdfPageSize.Width(b) - width) >= 0.5)
                .Select(NewPageResize).OfType<PdfPageResize>());
        if (pages.Count == 0) return;
        void Set(bool apply)
        {
            ClearSelection();
            foreach (var p in pages) SetPageWidth(p, apply ? width : null);
            MarkDirty();
        }
        Set(true);
        Undo.Push(() => Set(false), () => Set(true));
    }

    /// <summary>Drops a resize that hasn't been applied: back to the size the page had. False if there's none.</summary>
    public bool CancelPageResize()
    {
        if (EndPageResizeMode() is not { } resize) return false;
        SetPageWidth(resize, null);
        MarkDirty();
        return true;
    }

    private PdfPageResize? EndPageResizeMode()
    {
        if (_pageResize is not { } resize) return null;
        _pageResize = null;
        _pageSizeDrag = null;
        _bottomSpacer.Height = RestingSpacer;
        (ViewFor(resize.Block) as InkBlockView)?.EndResizeMode();
        return resize;
    }

    /// <summary>The + on a PDF page: a blank page of the same size below it.</summary>
    private void AddPdfPage(InkBlockView above)
    {
        var at = IndexOf(above) + 1;
        if (at <= 0) return;
        ClearSelection();
        Block page;
        try { page = Core.Import.PdfGroups.NewBlankPage(App.Library, above.Block); }
        catch (Exception ex)
        {
            App.Log("Adding a page failed: " + ex);
            Message?.Invoke("Couldn't add a page: " + ex.Message, InfoBarSeverity.Error);
            return;
        }
        var view = (InkBlockView)InsertBlockAt(at, page);
        Undo.Push(() => { if (ViewFor(page) is { } v) DeleteBlockWithInk(v); },
                  () => InsertBlockAt(Math.Min(at, _views.Count), page));
        FocusInk();
        // Bring the top of it into view, so it's clear that something was added.
        _blocksPanel.UpdateLayout();
        var top = view.TransformToVisual(_scroll).TransformPoint(new Point(0, 0)).Y;
        if (top > _scroll.ViewportHeight * 0.6) _scroll.ChangeView(null, _scroll.VerticalOffset + top - _scroll.ViewportHeight * 0.4, null);
    }

    /// <summary>Saves a drawing area as an image (ink in its real colours, cropped to the drawing).</summary>
    private async Task ExportInkImageAsync(InkBlockView ink, string format)
    {
        if (App.Window is null) return;
        var block = ink.Block;
        var png = format == "png";
        var name = (string.IsNullOrWhiteSpace(_page?.Title) ? "Drawing" : _page!.Title) + (png ? ".png" : ".jpg");
        var path = await new Services.Dialogs(App.Window).PickSaveFileAsync(name, png ? "PNG image" : "JPEG image", png ? ".png" : ".jpg");
        if (path is null) return;
        try
        {
            using var target = await InkImage.RenderAsync(block, png ? Microsoft.UI.Colors.Transparent : Microsoft.UI.Colors.White);
            await target.SaveAsync(path, png ? Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Png : Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Jpeg, 0.92f);
            Message?.Invoke("Saved " + Path.GetFileName(path), InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.Log("Image export failed: " + ex);
            Message?.Invoke("Couldn't save the image: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>
    /// Clears a drawing area: its own strokes, plus any "write over text" ink lying mostly inside the area's bounds.
    /// One undo brings both back, with annotations restored in their original order.
    /// </summary>
    private void ClearInk(InkBlockView ink)
    {
        var anns = _page?.Annotations;
        var r = BoundsInColumn(ink);
        var area = new RectF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
        var over = new List<(int Index, Stroke Stroke)>();
        if (anns is not null)
            for (int i = 0; i < anns.Count; i++)
                if (InkGeometry.IsMostlyInside(anns[i], area)) over.Add((i, anns[i]));
        if (ink.Block.Strokes.Count == 0 && over.Count == 0) return;
        ClearSelection();
        var old = ink.Block.Strokes.ToList();

        void Apply()
        {
            ink.Block.Strokes.Clear();
            if (anns is not null) foreach (var (_, st) in over) anns.Remove(st);
            ink.Redraw();
            _overlay.Invalidate();
            MarkDirty();
        }
        void Revert()
        {
            ClearSelection();
            ink.Block.Strokes.AddRange(old);
            if (anns is not null) foreach (var (i, st) in over) anns.Insert(Math.Min(i, anns.Count), st);
            ink.Redraw();
            _overlay.Invalidate();
            MarkDirty();
        }
        Apply();
        Undo.Push(Revert, () => { ClearSelection(); Apply(); });
        FocusInk();
    }

    /// <summary>
    /// Removes empty space above and below the writing: strokes move up to the trim margin from the top
    /// (keeping their positions relative to each other), then the area shrinks to the trim margin below the lowest stroke.
    /// Write-over-text ink that lies partly inside the area joins the area first and is kept whole: the trimmed area
    /// grows just enough to contain it, so trimming never cuts it off or leaves it stranded over other blocks.
    /// Drawing areas with a background (e.g. an imported PDF page) only trim the bottom, so ink stays on its page.
    /// </summary>
    private void TrimInk(InkBlockView ink)
    {
        var block = ink.Block;
        var canMove = block.ImagePath is null;
        var strokes = block.Strokes.ToList();

        // Write-over-text ink touching the area, in area coordinates (copies, for planning only).
        var anns = _page?.Annotations;
        var r = BoundsInColumn(ink);
        float ox = (float)r.Left, oy = (float)r.Top;
        var area = new RectF(ox, oy, (float)r.Width, (float)block.Height);
        var adopted = new List<(int Index, Stroke Stroke)>();
        var adoptedLocal = new List<Stroke>();
        if (anns is not null)
            for (int i = 0; i < anns.Count; i++)
            {
                if (!InkGeometry.Overlaps(anns[i], area)) continue;
                var local = anns[i].Clone();
                InkGeometry.Translate(local, -ox, -oy);
                // An area with a background can't move its ink down, so ink reaching above its top stays where it is.
                if (!canMove && InkGeometry.MinY(new[] { local }) < 0) continue;
                adopted.Add((i, anns[i]));
                adoptedLocal.Add(local);
            }

        var (dy, trimmed) = InkGeometry.PlanTrim(strokes, adoptedLocal, Tools.TrimMargin, canMove);
        if (dy is > 0 and < 1) dy = 0;
        var old = block.Height;
        if (dy == 0 && adopted.Count == 0 && Math.Abs(trimmed - old) < 1) return;
        ClearSelection();
        var moved = strokes.Concat(adopted.Select(a => a.Stroke)).ToList();

        void Apply()
        {
            var from = ink.ActualHeight > 0 ? ink.FlowHeight : old;
            foreach (var (_, st) in adopted)
            {
                anns!.Remove(st);
                InkGeometry.Translate(st, -ox, -oy);
                block.Strokes.Add(st);
            }
            if (dy != 0) foreach (var s in moved) InkGeometry.Translate(s, 0, -dy);
            ink.SetHeight(trimmed);
            ink.Redraw();
            if (adopted.Count > 0) _overlay.Invalidate();
            ink.AnimateLayoutFrom(from, dy);
            MarkDirty();
        }
        void Revert()
        {
            ClearSelection();
            var from = ink.ActualHeight > 0 ? ink.FlowHeight : trimmed;
            if (dy != 0) foreach (var s in moved) InkGeometry.Translate(s, 0, dy);
            foreach (var (i, st) in adopted)
            {
                block.Strokes.Remove(st);
                InkGeometry.Translate(st, ox, oy);
                anns!.Insert(Math.Min(i, anns.Count), st);
            }
            ink.SetHeight(old);
            ink.Redraw();
            if (adopted.Count > 0) _overlay.Invalidate();
            ink.AnimateLayoutFrom(from, -dy);
            MarkDirty();
        }
        Apply();
        Undo.Push(Revert, () => { ClearSelection(); Apply(); });
        FocusInk();
    }

    private void Renumber()
    {
        _blockPlaces = null;
        _blocksMoved = true;
        if (_batching) return;
        UpdateCombineBars();
        var counters = new int[8];
        foreach (var v in _views)
        {
            if (v is not TextBlockView t) { Array.Clear(counters); continue; }
            var b = t.Block;
            if (b.Type == BlockType.Numbered)
            {
                var lvl = Math.Clamp(b.Indent, 0, 7);
                counters[lvl]++;
                for (int i = lvl + 1; i < counters.Length; i++) counters[i] = 0;
                t.UpdateStyle(counters[lvl]);
            }
            else
            {
                if (!b.IsList) Array.Clear(counters);
                t.UpdateStyle();
            }
        }
    }

    // =====================================================================================  text selected across blocks

    /// <summary>Text selected from <c>First</c> at <c>Start</c> to <c>Last</c> at <c>End</c> (two different text blocks, in page order).</summary>
    private sealed record TextSelection(TextBlockView First, int Start, TextBlockView Last, int End);

    /// <summary>What deleting a selection across blocks changed, for Ctrl+Z.</summary>
    private sealed record TextJoin(Block First, string Joined, string Text, List<Quill.Core.Text.TextSpan> Spans,
        List<(Block Block, bool JoinNext)> Joins, List<(int Offset, TextBlockView View)> Removed);

    private TextBlockView? _dragText;   // the text box a mouse or pen drag started in
    private int _dragTextAnchor;        // where in it
    private TextSelection? _textSel;
    private HashSet<TextBlockView> _textSelShown = new();
    private TextJoin? _lastJoin;

    public void TextPointerPressed(TextBlockView view, PointerRoutedEventArgs e)
    {
        ClearTextSelection();
        _dragText = null;
        var pp = e.GetCurrentPoint(view.Editor);
        // Touch scrolls the page, Shift+click extends the box's own selection, other buttons don't select.
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch || e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift)) return;
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !pp.Properties.IsLeftButtonPressed) return;
        _dragText = view;
        _dragTextAnchor = view.SelectionStart;
        // The box may only put its caret down once the press is through; read the anchor again then.
        view.DispatcherQueue.TryEnqueue(() => { if (_dragText == view && _textSel is null) _dragTextAnchor = view.SelectionStart; });
    }

    private void ContinueTextDrag(PointerRoutedEventArgs e)
    {
        if (_dragText is not { } view) return;
        var pp = e.GetCurrentPoint(_blocksPanel);
        var down = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse ? pp.Properties.IsLeftButtonPressed : pp.IsInContact;
        if (!down) { EndTextDrag(); return; }
        var from = IndexOf(view);
        if (from < 0) { _dragText = null; return; }
        var (to, offset) = TextPositionAt(pp.Position);
        // Back inside the block it started in: that box's own selection is all there is.
        if (to < 0 || to == from) { ClearTextSelection(); return; }
        SetTextSelection(new(from, _dragTextAnchor), new(to, offset), dragging: view);
    }

    private void EndTextDrag()
    {
        if (_dragText is null) return;
        _dragText = null;
        // The caret goes to the selection's first block, which is the block that stays when it's deleted or typed over.
        if (_textSel is { } sel && IndexOf(sel.First) is var a and >= 0 && IndexOf(sel.Last) is var b and >= 0)
        {
            SetTextSelection(new(a, sel.Start), new(b, sel.End), dragging: null);
            if (_textSel is { } s2) s2.First.SelectRange(s2.Start, s2.First.Block.Text.Length);
        }
    }

    /// <summary>The block under a point of the blocks panel and, for text, the offset under it.</summary>
    private (int Index, int Offset) TextPositionAt(Point p)
    {
        for (int i = 0; i < _views.Count; i++)
        {
            var el = _views[i].Element;
            var bottom = el.TransformToVisual(_blocksPanel).TransformPoint(new Point(0, el.ActualHeight)).Y;
            if (p.Y < bottom || i == _views.Count - 1) return (i, OffsetIn(i, p));
        }
        return (-1, 0);
    }

    private int OffsetIn(int index, Point p) =>
        _views[index] is TextBlockView t ? t.OffsetAt(_blocksPanel.TransformToVisual(t.Editor).TransformPoint(p)) : 0;

    private List<string?> BlockTexts() => _views.Select(v => v is TextBlockView t ? t.Block.Text : null).ToList();

    /// <summary>Selects text from <paramref name="a"/> to <paramref name="b"/> (either order) and shows it in every block it covers.</summary>
    private void SetTextSelection(Quill.Core.Text.BlockPosition a, Quill.Core.Text.BlockPosition b, TextBlockView? dragging)
    {
        if (Quill.Core.Text.CrossBlockSelection.Normalize(BlockTexts(), a, b) is not { } r || r.Start.Block == r.End.Block)
        {
            ClearTextSelection();
            return;
        }
        var first = (TextBlockView)_views[r.Start.Block];
        var last = (TextBlockView)_views[r.End.Block];
        _textSel = new TextSelection(first, r.Start.Offset, last, r.End.Offset);
        var shown = new HashSet<TextBlockView>();
        for (int i = r.Start.Block; i <= r.End.Block; i++)
        {
            if (_views[i] is not TextBlockView t) continue;
            var (s, e) = Quill.Core.Text.CrossBlockSelection.RangeIn(r.Start, r.End, i, t.Block.Text.Length);
            t.ShowSelection(s, e, setRange: !ReferenceEquals(t, dragging));
            shown.Add(t);
        }
        foreach (var t in _textSelShown) if (!shown.Contains(t)) t.HideSelection();
        _textSelShown = shown;
    }

    private void ClearTextSelection()
    {
        _textSel = null;
        if (_textSelShown.Count == 0) return;
        foreach (var t in _textSelShown) t.HideSelection();
        _textSelShown = new();
    }

    /// <summary>The selection as page positions, or null (and no selection) if its blocks have gone.</summary>
    private (Quill.Core.Text.BlockPosition Start, Quill.Core.Text.BlockPosition End)? TextSelectionRange()
    {
        if (_textSel is not { } sel) return null;
        var a = IndexOf(sel.First);
        var b = IndexOf(sel.Last);
        if (a < 0 || b <= a) { ClearTextSelection(); return null; }
        return (new(a, Math.Min(sel.Start, sel.First.Block.Text.Length)), new(b, Math.Min(sel.End, sel.Last.Block.Text.Length)));
    }

    /// <summary>Ctrl+A: selects the text of every block on the page (false when there's only one text block).</summary>
    private bool SelectAllText()
    {
        var first = _views.FindIndex(v => v is TextBlockView);
        var last = _views.FindLastIndex(v => v is TextBlockView);
        if (first < 0 || last <= first) return false;
        SetTextSelection(new(first, 0), new(last, _views[last].Block.Text.Length), dragging: null);
        if (_textSel is not { } sel) return false;
        sel.First.SelectRange(0, sel.First.Block.Text.Length);
        return true;
    }

    public bool TextSelectionKey(TextBlockView view, VirtualKey key, bool ctrl, bool shift, bool alt)
    {
        if (TextSelectionRange() is not { } r)
            return ctrl && !shift && !alt && key == VirtualKey.A && SelectAllText();

        switch (key)
        {
            case VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
                or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
                or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
                or VirtualKey.LeftWindows or VirtualKey.RightWindows or VirtualKey.CapitalLock:
                return false; // a modifier on its way to a shortcut
        }

        if (ctrl && !alt)
        {
            switch (key)
            {
                case VirtualKey.A when !shift: SelectAllText(); return true;
                case VirtualKey.C or VirtualKey.Insert: CopyText(r); return true;
                case VirtualKey.X:
                    CopyText(r);
                    JoinTextSelection()?.DeleteSelectedText();
                    return true;
                case VirtualKey.V:
                    // Paste replaces the selection: join the blocks, then the first block pastes over what's left of it.
                    return JoinTextSelection() is not { } pasteInto || !ReferenceEquals(pasteInto, view);
                default:
                    // Other shortcuts (formatting, undo...) act on the focused block alone.
                    ClearTextSelection();
                    return false;
            }
        }

        switch (key)
        {
            case VirtualKey.Escape:
                ClearTextSelection();
                return true;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down
                or VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Tab:
                ClearTextSelection();
                return false;
            case VirtualKey.Back or VirtualKey.Delete:
            {
                var into = JoinTextSelection();
                // Joining already deleted everything when the selection started at the end of the first block.
                return into is null || !ReferenceEquals(into, view) || into.SelectionLength == 0;
            }
            case var k when IsTypingKey(k):
            {
                // Typing (or Enter) replaces the selection: join the blocks, then the first block types over the rest.
                var into = JoinTextSelection();
                return into is null || !ReferenceEquals(into, view);
            }
            default:
                return false; // function keys and the like leave the selection alone
        }
    }

    /// <summary>Keys that type something (letters, digits, punctuation, space) or Enter.</summary>
    private static bool IsTypingKey(VirtualKey key) =>
        key is >= VirtualKey.A and <= VirtualKey.Z
            or >= VirtualKey.Number0 and <= VirtualKey.Number9
            or >= VirtualKey.NumberPad0 and <= VirtualKey.Divide
            or VirtualKey.Space or VirtualKey.Enter
            || (int)key is >= 186 and <= 192 or >= 219 and <= 223 or 226; // OEM punctuation keys

    private void CopyText((Quill.Core.Text.BlockPosition Start, Quill.Core.Text.BlockPosition End) r)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(Quill.Core.Text.CrossBlockSelection.Text(BlockTexts(), r.Start, r.End).Replace("\n", "\r\n"));
            Clipboard.SetContent(data);
        }
        catch (Exception ex) { App.Log("Copying text failed: " + ex.Message); }
    }

    /// <summary>
    /// Deletes the selection's blocks after the first one and brings the last block's remaining text up into the
    /// first, leaving that block focused with its own selected part still selected (for the key to replace).
    /// Drawings, images and dividers in between stay. Returns the first block.
    /// </summary>
    private TextBlockView? JoinTextSelection()
    {
        if (TextSelectionRange() is not { } r) return null;
        var first = (TextBlockView)_views[r.Start.Block];
        var last = (TextBlockView)_views[r.End.Block];
        var fb = first.Block;
        var lb = last.Block;
        var joins = _views.Skip(r.Start.Block).Take(r.End.Block - r.Start.Block + 1).Select(v => (v.Block, v.Block.JoinNext)).ToList();
        var removed = new List<(int Offset, TextBlockView View)>();
        for (int i = r.Start.Block + 1; i <= r.End.Block; i++)
            if (_views[i] is TextBlockView t) removed.Add((i - r.Start.Block, t));
        var (text, spans) = Quill.Core.Text.CrossBlockSelection.Join(fb.Text, fb.Spans, fb.IsRich, lb.Text, lb.Spans, lb.IsRich, r.End.Offset);
        var undo = new TextJoin(fb, text, fb.Text, fb.Spans.ToList(), joins, removed);
        var selStart = r.Start.Offset;
        var selEnd = fb.Text.Length;
        ClearTextSelection();
        Batch(() => { foreach (var (_, v) in removed) RemoveBlock(v); });
        first.SetText(text, spans);
        _lastJoin = undo;
        first.SelectRange(selStart, selEnd);
        MarkDirty();
        return first;
    }

    public string? JoinedText(TextBlockView view) =>
        _lastJoin is { } j && ReferenceEquals(view.Block, j.First) ? j.Joined : null;

    public bool UndoTextJoin(TextBlockView view)
    {
        if (_lastJoin is not { } j || !ReferenceEquals(view.Block, j.First)) return false;
        var at = IndexOf(view);
        if (at < 0) return false;
        _lastJoin = null;
        ClearTextSelection();
        view.SetText(j.Text, j.Spans);
        // The same text boxes go back in: making a new one for every line made undo slow on a long page.
        Batch(() => { foreach (var (offset, v) in j.Removed) InsertViewAt(at + offset, v); });
        foreach (var (block, joinNext) in j.Joins) block.JoinNext = joinNext;
        MarkDirty();
        view.SelectRange(j.Text.Length, j.Text.Length);
        return true;
    }

    // =====================================================================================  block structure

    private int IndexOf(IBlockView v) => _views.IndexOf(v);
    private IBlockView? ViewFor(Block b) => _views.FirstOrDefault(v => v.Block == b);

    private IBlockView InsertBlockAt(int index, Block block)
    {
        index = Math.Clamp(index, 0, _views.Count);
        block.PageId = _page?.Id ?? "";
        var view = CreateView(block);
        InsertViewAt(index, view);
        return view;
    }

    private void InsertViewAt(int index, IBlockView view)
    {
        index = Math.Clamp(index, 0, _views.Count);
        _views.Insert(index, view);
        _blocksPanel.Children.Insert(index, view.Element);
        Renumber();
        MarkDirty();
    }

    private bool _batching;

    /// <summary>Adds or removes many blocks, going over the whole page once at the end instead of after each one.</summary>
    private void Batch(Action change)
    {
        _batching = true;
        try { change(); }
        finally { _batching = false; }
        Renumber();
        MarkDirty();
    }

    private void RemoveBlock(IBlockView view)
    {
        var i = IndexOf(view);
        if (i < 0) return;
        // A writing area stretched across this block now stretches from the block above to the one below.
        if (i > 0) _views[i - 1].Block.JoinNext &= view.Block.JoinNext;
        _views.RemoveAt(i);
        _blocksPanel.Children.RemoveAt(i);
        if (_focused == view) _focused = null;
        if (_views.Count == 0) InsertBlockAt(0, new Block { Type = BlockType.Paragraph });
        Renumber();
        MarkDirty();
    }

    public void BlockChanged(Block block) => MarkDirty();

    public void BlockFocused(IBlockView view)
    {
        _focused = view;
        // A mouse or finger press on the selection also lands on the text box under it, which takes focus a moment
        // later. That used to clear the selection right after a handle drag (or even mid-drag).
        var touchedSelection = _gesture is Gesture.Resize or Gesture.Rotate or Gesture.MoveSelection
            || Environment.TickCount64 - _selectionTouchedAt < 600;
        if (_selection.Count > 0 && !touchedSelection) ClearSelection();
        // Text selected across blocks keeps the caret in its first block; the caret anywhere else ends it.
        if (_textSel is { } ts && !ReferenceEquals(view, ts.First)) ClearTextSelection();
        if (view is not TextBlockView) _formatBar.Update(null);
        else _formatBar.SetHiddenForPen(false);
    }

    /// <summary>The text block the formatting bar acts on (the last one that had the caret).</summary>
    public TextBlockView? FocusedText => _focused is TextBlockView t && _views.Contains(t) ? t : null;

    public void FormatChanged(TextBlockView view)
    {
        if (ReferenceEquals(view, _focused)) _formatBar.Update(view.GetFormatState());
    }

    public void EditLinkRequested(TextBlockView view)
    {
        _focused = view;
        _formatBar.ShowLinkEditor();
    }

    public void RequestInsertImage() => _ = InsertImageFromPickerAsync();

    /// <summary>Applies a paragraph style from the formatting bar (Title, Heading 1, a list, ...), or turns a list back into text.</summary>
    public void SetParagraphStyle(TextBlockView view, BlockType type)
    {
        ChangeType(view, type);
        FormatChanged(view);
    }

    public void SplitBlock(TextBlockView view, int caret, int selectionEnd)
    {
        var b = view.Block;
        var text = b.Text;
        caret = Math.Clamp(caret, 0, text.Length);
        var end = Math.Clamp(selectionEnd, caret, text.Length);
        var afterSpans = Quill.Core.Text.RichText.Slice(b.Spans, end, text.Length);
        var after = text[end..];
        // Enter at the end of the text, as when typing on, leaves this block as it is.
        if (caret < text.Length) view.SetText(text[..caret], Quill.Core.Text.RichText.Slice(b.Spans, 0, caret));
        var t = b.Type;
        var next = new Block
        {
            Type = t is BlockType.Bullet or BlockType.Numbered or BlockType.Checklist ? t : BlockType.Paragraph,
            Indent = b.IsList ? b.Indent : 0,
            Text = after,
            Spans = afterSpans,
            Align = t is BlockType.Code or BlockType.Math ? default : b.Align,
            LineSpacing = b.LineSpacing,
            JoinNext = b.JoinNext, // the second half stays in the same writing area
        };
        var nv = (TextBlockView)InsertBlockAt(IndexOf(view) + 1, next);
        nv.DispatcherQueue.TryEnqueue(() => nv.FocusText(false));
        MarkDirty();
    }

    public void MergeWithPrevious(TextBlockView view)
    {
        var i = IndexOf(view);
        if (i <= 0) return;
        var prev = _views[i - 1];
        if (prev is TextBlockView pt && pt.Block.Type is not (BlockType.Code or BlockType.Math))
        {
            var caret = pt.Block.Text.Length;
            var spans = pt.Block.IsRich && view.Block.IsRich
                ? Quill.Core.Text.RichText.Concat(pt.Block.Spans, caret, view.Block.Spans)
                : new List<Quill.Core.Text.TextSpan>();
            pt.SetText(pt.Block.Text + view.Block.Text, spans);
            pt.Block.JoinNext = view.Block.JoinNext; // the joined text keeps the lower block's place in a writing area
            RemoveBlock(view);
            pt.FocusText(caret: caret);
        }
        else if (prev is DividerBlockView)
        {
            RemoveBlock(prev);
        }
        else if (view.Block.Text.Length == 0)
        {
            RemoveBlock(view);
            FocusNeighbour(prev, -1, true);
        }
    }

    /// <summary>Moves the caret to the nearest text block above (<paramref name="direction"/> -1) or below (1) the view.</summary>
    public void FocusNeighbour(IBlockView? view, int direction, bool caretAtEnd)
    {
        if (direction is not (1 or -1)) throw new ArgumentOutOfRangeException(nameof(direction)); // 0 would never end
        var i = view is null ? (direction > 0 ? -1 : _views.Count) : IndexOf(view);
        for (int j = i + direction; j >= 0 && j < _views.Count; j += direction)
        {
            if (_views[j] is TextBlockView t)
            {
                t.FocusText(caretAtEnd);
                _scroll.DispatcherQueue.TryEnqueue(() => t.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false }));
                return;
            }
        }
        if (direction < 0 && _editingTitle) _title.Focus(FocusState.Programmatic);
    }

    public void ChangeType(TextBlockView view, BlockType type)
    {
        if (type == BlockType.Divider)
        {
            var i = IndexOf(view);
            var divider = new Block { Type = BlockType.Divider };
            RemoveBlock(view);
            InsertBlockAt(i, divider);
            var p = (TextBlockView)InsertBlockAt(i + 1, new Block { Type = BlockType.Paragraph });
            p.FocusText();
            return;
        }
        view.Block.Type = type;
        if (!view.Block.IsList) view.Block.Indent = 0;
        Renumber();
        MarkDirty();
        FormatChanged(view); // the formatting bar shows the new style and its font size
    }

    public void ApplySlashCommand(TextBlockView view, Quill.Core.Commands.SlashCommand command)
    {
        var index = IndexOf(view);
        if (index < 0) return;
        var empty = view.Block.Text.Trim().Length == 0;
        if (command.Action == Quill.Core.Commands.SlashAction.DrawingArea)
        {
            // An empty line becomes the drawing area (the empty paragraph stays below it to keep typing);
            // otherwise the drawing area goes under this block.
            var at = empty ? index : index + 1;
            var block = new Block { Type = BlockType.Ink, Height = 260 };
            InsertBlockAt(at, block);
            Undo.Push(() => RemoveBlock(ViewFor(block)!), () => InsertBlockAt(at, block));
            if (!empty && at + 1 >= _views.Count) InsertBlockAt(at + 1, new Block { Type = BlockType.Paragraph });
            return;
        }

        var type = command.BlockType;
        if (empty)
        {
            view.SetText("");
            ChangeType(view, type);
            if (type != BlockType.Divider) view.DispatcherQueue.TryEnqueue(() => view.FocusText());
            return;
        }
        // The block has text: add the new block underneath, like Notion.
        if (type == BlockType.Divider)
        {
            InsertBlockAt(index + 1, new Block { Type = BlockType.Divider });
            var p = (TextBlockView)InsertBlockAt(index + 2, new Block { Type = BlockType.Paragraph });
            p.DispatcherQueue.TryEnqueue(() => p.FocusText());
            return;
        }
        var keepIndent = view.Block.IsList && type is BlockType.Bullet or BlockType.Numbered or BlockType.Checklist;
        var next = (TextBlockView)InsertBlockAt(index + 1, new Block { Type = type, Indent = keepIndent ? view.Block.Indent : 0 });
        next.DispatcherQueue.TryEnqueue(() => next.FocusText());
    }

    public void LeaveBlock(TextBlockView view)
    {
        var i = IndexOf(view);
        if (i < 0) return;
        if (i + 1 < _views.Count && _views[i + 1] is TextBlockView { Block.Type: not BlockType.Math } t)
        {
            t.FocusText(false);
            return;
        }
        InsertBlockAfter(view, new Block { Type = BlockType.Paragraph }, true);
    }

    public void DeleteBlock(IBlockView view)
    {
        if (view is InkBlockView ink) { DeleteInk(ink); return; }
        var i = IndexOf(view);
        if (i < 0) return;
        var block = view.Block;
        // Writing over the block leaves with it; undo brings both back (text blocks too, when they had writing on them).
        var hadInk = _page is not null && _inkAnchors.HasInk(block.Id, _page.Annotations);
        DeleteBlockWithInk(view);
        if (block.Type is BlockType.Image or BlockType.Divider || hadInk)
            Undo.Push(() => InsertBlockAt(Math.Min(i, _views.Count), block),
                      () => { if (ViewFor(block) is { } v) DeleteBlockWithInk(v); });
        if (i == 0 || i > _views.Count) return;
        // The caret goes to the end of the text above. Below a drawing, picture or divider it goes to the next text
        // down the page, or else to the nearest above.
        if (_views[i - 1] is TextBlockView above) above.FocusText();
        else if (_views.Skip(i).Any(v => v is TextBlockView)) FocusNeighbour(_views[i - 1], 1, false);
        else FocusNeighbour(_views[i - 1], -1, true);
    }

    /// <summary>Removes a block on purpose: write-over ink tied to it is set aside with it (see ReconcileInk).</summary>
    private void DeleteBlockWithInk(IBlockView view)
    {
        _deletingBlocks.Add(view.Block.Id);
        RemoveBlock(view);
    }

    public void InsertBlockAfter(IBlockView view, Block block, bool focus)
    {
        var v = InsertBlockAt(IndexOf(view) + 1, block);
        if (focus && v is TextBlockView t) t.DispatcherQueue.TryEnqueue(() => t.FocusText());
    }

    private void FocusEndOfPage()
    {
        if (_page is null) return;
        if (_views.LastOrDefault() is TextBlockView { Block.Type: BlockType.Paragraph } last && last.Block.Text.Length == 0)
        {
            last.FocusText();
            return;
        }
        var v = (TextBlockView)InsertBlockAt(_views.Count, new Block { Type = BlockType.Paragraph });
        v.DispatcherQueue.TryEnqueue(() => v.FocusText());
    }

    /// <summary>Inserts a new block after the focused one (or replaces the focused block if it's an empty paragraph).</summary>
    public void InsertBlock(BlockType type)
    {
        if (_page is null) return;
        if (type == BlockType.Ink) { InsertInkBlock(); return; }
        if (_focused is TextBlockView t && t.Block.Type == BlockType.Paragraph && t.Block.Text.Length == 0 && type != BlockType.Divider)
        {
            ChangeType(t, type);
            t.FocusText();
            return;
        }
        var at = _focused is null ? _views.Count : IndexOf(_focused) + 1;
        var v = InsertBlockAt(at, new Block { Type = type });
        if (type == BlockType.Divider) v = InsertBlockAt(at + 1, new Block { Type = BlockType.Paragraph });
        if (v is TextBlockView tv) tv.DispatcherQueue.TryEnqueue(() => tv.FocusText());
    }

    public InkBlockView InsertInkBlock(double height = 260)
    {
        var at = _focused is null ? _views.Count : IndexOf(_focused) + 1;
        var block = new Block { Type = BlockType.Ink, Height = height };
        var view = (InkBlockView)InsertBlockAt(at, block);
        Undo.Push(() => RemoveBlock(ViewFor(block)!), () => InsertBlockAt(at, block));
        return view;
    }

    public async Task InsertImageFileAsync(string path)
    {
        if (_page is null) return;
        var rel = App.Library.ImportAttachment(path);
        var at = _focused is null ? _views.Count : IndexOf(_focused) + 1;
        InsertBlockAt(at, new Block { Type = BlockType.Image, ImagePath = rel });
        await Task.CompletedTask;
    }

    /// <summary>The block menu that is opening, open or closing, and the block it belongs to.</summary>
    private MenuFlyout? _blockMenu;
    private IBlockView? _blockMenuView;
    private bool _blockMenuClosing;
    private long _blockMenuAt;
    /// <summary>A block menu asked for while another was still up. It opens once that one has closed.</summary>
    private (IBlockView View, FrameworkElement Anchor)? _nextBlockMenu;

    /// <summary>
    /// Opens a block's menu, one at a time: until a menu has opened, the grip keeps the keyboard focus, so fast keys
    /// press it again and again.
    /// </summary>
    public void ShowBlockMenu(IBlockView view, FrameworkElement anchor)
    {
        // One that isn't open 2 seconds later was dropped without ever opening, so it doesn't count.
        if (_blockMenu is { } current && (current.IsOpen || Environment.TickCount64 - _blockMenuAt < 2000))
        {
            if (view == _blockMenuView && !_blockMenuClosing) return;
            _nextBlockMenu = (view, anchor);
            if (!_blockMenuClosing) current.Hide();
            return;
        }
        if (anchor.XamlRoot is null || !anchor.IsLoaded) return; // its block is gone
        var target = new MenuTarget { View = view };
        var menu = BuildBlockMenu(target, text: view is TextBlockView, ink: view is InkBlockView);
        _blockMenu = menu;
        _blockMenuView = view;
        _blockMenuClosing = false;
        _blockMenuAt = Environment.TickCount64;
        menu.Closing += (_, _) => { if (_blockMenu == menu) _blockMenuClosing = true; };
        menu.Closed += (_, _) =>
        {
            // The menu is kept (see KeptMenus), but its block needn't be. Later, in case the click is still to come.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => target.View = null);
            if (_blockMenu != menu) return;
            _blockMenu = null;
            _blockMenuView = null;
            if (_nextBlockMenu is not { } next) return;
            _nextBlockMenu = null;
            DispatcherQueue.TryEnqueue(() => { if (IndexOf(next.View) >= 0) ShowBlockMenu(next.View, next.Anchor); });
        };
        menu.ShowAt(anchor);
    }

    /// <summary>The block a menu's commands act on.</summary>
    private sealed class MenuTarget { public IBlockView? View; }

    private MenuFlyout BuildBlockMenu(MenuTarget target, bool text, bool ink)
    {
        var menu = KeptMenus.New();
        void Item(MenuFlyoutSubItem? parent, string text, string glyph, Action<IBlockView> a)
        {
            var it = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            it.Click += (_, _) => { if (target.View is { } view && IndexOf(view) >= 0) a(view); };
            if (parent is not null) parent.Items.Add(it);
            else menu.Items.Add(it);
        }

        if (text)
        {
            var turn = new MenuFlyoutSubItem { Text = "Turn into", Icon = new FontIcon { Glyph = "" } };
            Item(turn, "Text", "", v => ChangeType((TextBlockView)v, BlockType.Paragraph));
            Item(turn, "Title", "", v => ChangeType((TextBlockView)v, BlockType.Title));
            Item(turn, "Subtitle", "", v => ChangeType((TextBlockView)v, BlockType.Subtitle));
            Item(turn, "Heading 1", "", v => ChangeType((TextBlockView)v, BlockType.Heading1));
            Item(turn, "Heading 2", "", v => ChangeType((TextBlockView)v, BlockType.Heading2));
            Item(turn, "Heading 3", "", v => ChangeType((TextBlockView)v, BlockType.Heading3));
            Item(turn, "Bulleted list", "", v => ChangeType((TextBlockView)v, BlockType.Bullet));
            Item(turn, "Numbered list", "", v => ChangeType((TextBlockView)v, BlockType.Numbered));
            Item(turn, "Checklist", "", v => ChangeType((TextBlockView)v, BlockType.Checklist));
            Item(turn, "Quote", "", v => ChangeType((TextBlockView)v, BlockType.Quote));
            Item(turn, "Code", "", v => ChangeType((TextBlockView)v, BlockType.Code));
            Item(turn, "Math equation", "\uE8EF", v => { ChangeType((TextBlockView)v, BlockType.Math); ((TextBlockView)v).FocusText(); });
            menu.Items.Add(turn);
        }
        if (ink)
        {
            Item(null, "Convert handwriting to text", "", v =>
            {
                var d = (InkBlockView)v;
                _ = ConvertStrokesAsync(d.Block.Strokes.Select(s => (d.Block.Strokes, s, (InkBlockView?)d)).ToList());
            });
            Item(null, "Clear ink", "", v => ClearInk((InkBlockView)v));
            Item(null, "Trim empty space", "\uE7A8", v => TrimInk((InkBlockView)v));
        }
        Item(null, "Add text below", "", v => InsertBlockAfter(v, new Block { Type = BlockType.Paragraph }, true));
        Item(null, "Add drawing area below", "", v =>
        {
            _focused = v;
            InsertInkBlock();
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        Item(null, "Move up", "", v => Move(v, -1));
        Item(null, "Move down", "", v => Move(v, 1));
        Item(null, "Delete block", "", v => DeleteBlock(v));
        return menu;
    }

    private void Move(IBlockView view, int dir)
    {
        var i = IndexOf(view);
        var j = i + dir;
        if (i < 0 || j < 0 || j >= _views.Count) return;
        MoveTo(view, j);
        Undo.Push(() => MoveTo(view, i), () => MoveTo(view, j));
    }

    /// <summary>Puts a block at position <paramref name="to"/> in the page (an index into the blocks as they are after it's taken out).</summary>
    private void MoveTo(IBlockView view, int to)
    {
        var i = IndexOf(view);
        if (i < 0) return;
        to = Math.Clamp(to, 0, _views.Count - 1);
        if (to == i) return;
        // Writing areas stretched by hand close up behind the block, and one it lands inside takes it in.
        if (i > 0) _views[i - 1].Block.JoinNext &= view.Block.JoinNext;
        _views.RemoveAt(i);
        _blocksPanel.Children.RemoveAt(i);
        _views.Insert(to, view);
        _blocksPanel.Children.Insert(to, view.Element);
        view.Block.JoinNext = to > 0 && _views[to - 1].Block.JoinNext;
        Renumber();
        MarkDirty();
    }

    // =====================================================================================  dragging blocks by their grip

    public void BeginBlockDrag(IBlockView view)
    {
        if (_page is null || IndexOf(view) < 0) return;
        if (_dragView is not null) EndBlockDrag();
        _dragView = view;
        _dropIndex = -1;
        _dragGroups = InkGroups();
        // Blocks joined by writing over text move as one, so the writing stays whole.
        var i = IndexOf(view);
        var (first, last) = _dragGroups is { } g ? TextInkAnchors.Extend(g, i, i) : (i, i);
        _dragGroup = _views.GetRange(first, last - first + 1);
        foreach (var v in _dragGroup) v.Element.Opacity = 0.45;
        if (_dragGroup.Count > 1)
        {
            _inkBorderTimer.Stop();
            SetInkBorder((first, last));
        }
    }

    /// <summary>The group number of each block joined by writing over text (see TextInkAnchors.Groups), or null.</summary>
    private int[]? InkGroups()
    {
        if (_page is null || (_page.Annotations.Count == 0 && !_views.Any(v => v.Block.JoinNext))) return null;
        ReconcileInk();
        return CurrentSlots() is { } slots ? _inkAnchors.Groups(_page.Annotations, slots, JoinFlags()) : null;
    }

    private int[]? _dragGroups;

    public void ContinueBlockDrag(PointerRoutedEventArgs e) =>
        DragBlockTo(e.GetCurrentPoint(_column).Position.Y, e.GetCurrentPoint(_scroll).Position.Y);

    /// <summary>Marks where the dragged block would land for a pointer at <paramref name="y"/> (column coordinates).</summary>
    private void DragBlockTo(double y, double yInViewport)
    {
        if (_dragView is null) return;

        // Near the top or bottom of the window, scroll so the block can travel the whole page.
        const double edge = 48;
        var step = yInViewport < edge ? -(edge - yInViewport) : yInViewport > _scroll.ViewportHeight - edge ? yInViewport - (_scroll.ViewportHeight - edge) : 0;
        if (step != 0) _scroll.ChangeView(null, Math.Max(0, _scroll.VerticalOffset + step * 0.6), null, true);

        // The drop slot is before the first block whose middle is below the pointer.
        y = ToFlow(y);
        var places = BlockBounds();
        var k = 0;
        for (; k < _views.Count; k++)
        {
            var r = places[k];
            if (y < r.Top + r.Height / 2) break;
        }
        var from = IndexOf(_dragGroup?[0] ?? _dragView);
        var count = _dragGroup?.Count ?? 1;
        // Right where it already is, or between two blocks joined by writing over text (it would land under the writing).
        var g = _dragGroups;
        var insideGroup = g is not null && k > 0 && k < g.Length && g[k - 1] >= 0 && g[k - 1] == g[k];
        if ((k >= from && k <= from + count) || insideGroup)
        {
            _dropIndex = -1;
            _dropLine.Visibility = Visibility.Collapsed;
            return;
        }
        _dropIndex = k;
        var lineY = k < _views.Count ? ToScreen(places[k].Top) : ToScreen(places[^1].Bottom, bottomEdge: true);
        _dropLine.Margin = new Thickness(0, lineY - _column.Padding.Top - 1.5, 0, 0);
        _dropLine.Visibility = Visibility.Visible;
    }

    public void EndBlockDrag()
    {
        var view = _dragView;
        if (view is null) return;
        var group = _dragGroup ?? new List<IBlockView> { view };
        _dragView = null;
        _dragGroup = null;
        _dragGroups = null;
        foreach (var v in group) v.Element.Opacity = 1;
        _dropLine.Visibility = Visibility.Collapsed;
        if (_inkBorder is not null) _inkBorderTimer.Start();
        var from = IndexOf(group[0]);
        var k = _dropIndex;
        _dropIndex = -1;
        if (from < 0 || k < 0) return;
        var to = k > from ? k - group.Count : k;
        if (to == from) return;
        MoveGroupTo(group, to);
        if (_inkBorder is not null) _inkBorder = (to, to + group.Count - 1);
        Undo.Push(() => MoveGroupTo(group, from), () => MoveGroupTo(group, to));
    }

    /// <summary>
    /// Puts a run of blocks at position <paramref name="to"/> (an index into the blocks as they are after the run is
    /// taken out), keeping their order. Write-over ink follows once they're laid out (ReconcileInk).
    /// </summary>
    private void MoveGroupTo(IReadOnlyList<IBlockView> group, int to)
    {
        if (group.Count == 1) { MoveTo(group[0], to); return; }
        if (group.Any(v => IndexOf(v) < 0)) return;
        foreach (var v in group)
        {
            var i = IndexOf(v);
            _views.RemoveAt(i);
            _blocksPanel.Children.RemoveAt(i);
        }
        to = Math.Clamp(to, 0, _views.Count);
        for (int j = 0; j < group.Count; j++)
        {
            _views.Insert(to + j, group[j]);
            _blocksPanel.Children.Insert(to + j, group[j].Element);
        }
        Renumber();
        MarkDirty();
    }

    private static bool IsInGrip(object? source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is BlockHandle) return true;
        return false;
    }

    /// <summary>The block whose grip is showing under <paramref name="p"/> (column coordinates), for the pen.</summary>
    private IBlockView? BlockGripAt(StrokePoint p)
    {
        foreach (var (v, grip) in _areaGrips)
        {
            if (!grip.IsShown || grip.ActualWidth <= 0 || IndexOf(v) < 0) continue;
            var r = BoundsInColumn(grip);
            const double slack = 4;
            if (p.X >= r.Left - slack && p.X <= r.Right + slack && p.Y >= r.Top - slack && p.Y <= r.Bottom + slack) return v;
        }
        foreach (var v in _views)
        {
            var h = v.Handle;
            if (!h.IsShown || h.Visibility != Visibility.Visible || h.ActualWidth <= 0) continue;
            var r = BoundsInColumn(h);
            const double slack = 4; // a pen tip is precise, but not that precise
            if (p.X >= r.Left - slack && p.X <= r.Right + slack && p.Y >= r.Top - slack && p.Y <= r.Bottom + slack) return v;
        }
        return null;
    }

    // =====================================================================================  pen routing

    private void SetInputLayer(bool on)
    {
        if (Tools.DrawWithMouseAndTouch) on = true;
        if (_inputLayer.IsHitTestVisible != on) _inputLayer.IsHitTestVisible = on;
    }

    private void OnPagePointer(object sender, PointerRoutedEventArgs e)
    {
        if (_page is null) return;
        if (_gesture == Gesture.None) UpdateInkHover(HoverPoint(e.GetCurrentPoint(_column)));
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen)
        {
            SetInputLayer(true);
            _formatBar.SetHiddenForPen(true);
        }
        else if (_gesture == Gesture.None)
        {
            SetInputLayer(false);
            // A mouse back on the page means the pen is put away (unless the mouse draws too).
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !Tools.DrawWithMouseAndTouch) _formatBar.SetHiddenForPen(false);
        }
    }

    private void OnPagePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_page is null || _gesture != Gesture.None) return;
        // The pen came down without hovering first (or landed on a text box): take over now.
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen || Tools.DrawWithMouseAndTouch)
        {
            SetInputLayer(true);
            _formatBar.SetHiddenForPen(true);
            BeginInput(e);
        }
        else
        {
            _formatBar.SetHiddenForPen(false);
            TryTouchSelect(e);
        }
    }

    private bool AcceptsDevice(PointerRoutedEventArgs e) =>
        e.Pointer.PointerDeviceType == PointerDeviceType.Pen || Tools.DrawWithMouseAndTouch;

    private void Capture(PointerRoutedEventArgs e, PointerPoint pp)
    {
        _pointerId = e.Pointer.PointerId;
        _inputLayer.CapturePointer(e.Pointer);
        _lastPoint = new Point(pp.Position.X, ToFlow(pp.Position.Y));
        _live.Clear();
    }

    private void BeginInput(PointerRoutedEventArgs e)
    {
        if (_page is null || _gesture != Gesture.None) return;
        if (!AcceptsDevice(e))
        {
            SetInputLayer(false);
            return;
        }
        var pp = e.GetCurrentPoint(_column);
        var props = pp.Properties;
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !props.IsLeftButtonPressed) return;
        var p = ToPoint(pp);
        // In page view the pen can also come down on empty paper below a page's blocks, or between two sheets.
        var zone = ZoneAt(pp);

        // Buttons and grips inside the page: the pen lands on this input layer, not on them, so route it by hand.
        if (_pageResize is not null)
        {
            e.Handled = true;
            // Until the size is applied or dropped, only the buttons take the pen: ink would shift with the page.
            if (!OnPageSizeHandle(new Point(p.X, p.Y))) { FooterActionAt(p)?.Invoke(); return; }
            Capture(e, pp);
            _gesture = Gesture.PageSize;
            BeginPageSizeDrag(pp.Position);
            return;
        }
        if (zone == PageZone.Content && PenAreaEdgeAt(p) is { } edgeTop)
        {
            Capture(e, pp);
            _gesture = Gesture.AreaEdge;
            BeginAreaEdge(edgeTop);
            e.Handled = true;
            return;
        }
        if (zone == PageZone.Content && BlockGripAt(p) is { } gripView)
        {
            Capture(e, pp);
            _gesture = Gesture.BlockDrag;
            _penGripView = gripView;
            _penGripStart = pp.Position;
            _penGripMoved = false;
            e.Handled = true;
            return;
        }
        if (zone == PageZone.Content && FooterActionAt(p) is { } footerAction)
        {
            footerAction();
            e.Handled = true;
            return;
        }
        Capture(e, pp);
        var isPen = e.Pointer.PointerDeviceType == PointerDeviceType.Pen;
        var barrel = isPen && props.IsBarrelButtonPressed;
        var erase = props.IsEraser || props.IsInverted || Tools.Tool == InkTool.Eraser;
        var lasso = Tools.Tool == InkTool.Lasso || (barrel && Tools.PenButton == PenButtonAction.Lasso);
        var straight = barrel && Tools.PenButton == PenButtonAction.StraightLine;

        if (erase)
        {
            _gesture = Gesture.Erase;
            _erased.Clear();
            if (zone == PageZone.Content) EraseAt(p);
        }
        else if (TryBeginSelectionEdit(p, e.Pointer.PointerDeviceType))
        {
            // resize handle or move
        }
        else if (lasso)
        {
            ClearSelection();
            _gesture = Gesture.Lasso;
            _rectSelect = Tools.LassoMode == LassoMode.Rectangle;
            _shapeStart = p;
            _live.Add(p);
        }
        else
        {
            ClearSelection();
            if (zone == PageZone.Between)
            {
                // Off the paper: there's nothing to write on.
                _inputLayer.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
                return;
            }
            BeginOnPage(pp);
            p = StrokePointAt(pp);
            _liveStroke = Tools.NewStroke();
            _liveAdaptive = !StartsOnLightBackground(p);
            if (straight)
            {
                _liveStroke.Uniform = true;
                _gesture = Gesture.Shape;
                _shapeKind = ShapeKind.Line;
            }
            else if (Tools.Tool is InkTool.Line or InkTool.Shape)
            {
                _gesture = Gesture.Shape;
                _shapeKind = Tools.Tool == InkTool.Line ? ShapeKind.Line : Tools.Shape;
            }
            else
            {
                _gesture = Gesture.Stroke;
            }
            _shapeStart = p;
            _live.Add(p);
            BeginInkBorder();
        }
        e.Handled = true;
        _overlay.Invalidate();
    }

    /// <summary>
    /// Finger or mouse (when they don't draw): touching ink selects it, and touching the selection moves or
    /// resizes it. Anywhere else they keep scrolling and selecting text as usual.
    /// </summary>
    private void TryTouchSelect(PointerRoutedEventArgs e)
    {
        var pp = e.GetCurrentPoint(_column);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !pp.Properties.IsLeftButtonPressed) return;
        var p = ToPoint(pp);
        if (FooterActionAt(p) is not null) return; // their own buttons handle mouse and touch
        if (IsInGrip(e.OriginalSource)) return;   // a block's grip drags the block itself
        if (_pageResize is not null) return;      // no moving ink around while its page is being resized

        if (!TryBeginSelectionEdit(p, e.Pointer.PointerDeviceType))
        {
            var touch = e.Pointer.PointerDeviceType == PointerDeviceType.Touch;
            var onShapeTarget = e.OriginalSource is FrameworkElement { Tag: var tag } && tag == ShapeTargetTag;
            var hit = HitStroke(p, (onShapeTarget ? TouchGrab : touch ? 18f : 8f) / Math.Max(0.25f, _scroll.ZoomFactor));
            if (hit is null)
            {
                if (_selection.Count > 0)
                {
                    // A finger tapping outside the selection deselects it. The text box under the finger focuses
                    // when it lifts, and the ScrollViewer used to scroll to it: the page jumped after a resize.
                    if (touch) _dismissPointer = e.Pointer.PointerId;
                    ClearSelection();
                }
                if (!StartsMouseRectSelect(e, p)) return;
            }
            else
            {
                SelectAround(hit.Value);
                _gesture = Gesture.MoveSelection;
                _moveDx = _moveDy = 0;
            }
        }

        if (_gesture != Gesture.Lasso) _selectionTouchedAt = Environment.TickCount64;
        SetInputLayer(true);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            // Stop any pan that already started from under the finger (this must be called on an element
            // inside the ScrollViewer), before locking scrolling, so the page doesn't jump.
            (e.OriginalSource as UIElement ?? _column).CancelDirectManipulations();
        }
        Capture(e, pp);
        if (_gesture == Gesture.Lasso) _live.Add(p); // Capture cleared it
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            // Keep the finger from panning the page while it drags the selection.
            _scroll.VerticalScrollMode = ScrollMode.Disabled;
            _scroll.HorizontalScrollMode = ScrollMode.Disabled;
            _scrollLocked = true;
        }
        e.Handled = true;
        _overlay.Invalidate();
    }

    // A mouse rectangle select that started on the empty space below the page (a click there still adds a line).
    private bool _mouseRectFromSpacer;

    /// <summary>
    /// A mouse press on the page that isn't on text or a control (blank space, a drawing area) starts a rectangle
    /// select, like a desktop: drag a box around ink to select it. Presses on text keep selecting text.
    /// </summary>
    private bool StartsMouseRectSelect(PointerRoutedEventArgs e, StrokePoint p)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return false;
        if (e.Handled) return false; // a text box, button or other control already took the press
        _mouseRectFromSpacer = false;
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != _scroll; d = VisualTreeHelper.GetParent(d))
        {
            if (d is TextBox or RichEditBox or Microsoft.UI.Xaml.Controls.Primitives.ButtonBase) return false;
            if (d == _bottomSpacer) _mouseRectFromSpacer = true;
        }
        _gesture = Gesture.Lasso;
        _rectSelect = true;
        _shapeStart = p;
        return true;
    }

    /// <summary>Screen pixels around a handle or shape that a finger can grab (TryBeginSelectionEdit's touch zone).</summary>
    private const float TouchGrab = 26;

    private static Border NewTouchTarget() => new()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        CornerRadius = new CornerRadius(999),
        // Anything but System: the ScrollViewer won't pan or zoom for a contact that starts here.
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY,
    };

    /// <summary>
    /// Keeps invisible touch targets over every shape and line, and over the selection's frame and handles,
    /// so touch on them moves or resizes ink instead of panning the page.
    /// </summary>
    private void SyncTouchTargets()
    {
        if (_page is null) return;
        Point o; // column coordinates -> canvas coordinates (the column's padding)
        try { o = _column.TransformToVisual(_handleTargets).TransformPoint(new Point(0, 0)); }
        catch { return; }
        var zoom = Math.Max(0.25f, _scroll.ZoomFactor);
        var r = TouchGrab / zoom; // column units (the column is zoomed)

        // Selection handles and frame.
        var handles = _selection.Count > 0 ? SelectionHandlePoints() : Array.Empty<(float X, float Y)>();
        if (RotateHandlePoint() is { } rot) handles = handles.Append(rot).ToArray();
        while (_handleBorders.Count > handles.Length)
        {
            _handleTargets.Children.Remove(_handleBorders[^1]);
            _handleBorders.RemoveAt(_handleBorders.Count - 1);
        }
        while (_handleBorders.Count < handles.Length)
        {
            var t = NewTouchTarget();
            Canvas.SetZIndex(t, 1);
            _handleBorders.Add(t);
            _handleTargets.Children.Add(t);
        }
        for (int i = 0; i < handles.Length; i++)
        {
            var t = _handleBorders[i];
            t.Width = t.Height = 2 * r;
            Canvas.SetLeft(t, handles[i].X - r + o.X);
            Canvas.SetTop(t, ToScreen(handles[i].Y) - r + o.Y);
        }
        if (_selection.Count > 0 && !_freshShape && !IsLineSelection)
        {
            var f = SelectionFrameLocal().Inflate(6);
            var (fx, fy) = InkGeometry.Rotate(f.X, f.Y, _selAngle);
            _frameTarget.Width = Math.Max(0, f.Width);
            _frameTarget.Height = Math.Max(0, _selAngle == 0 ? ToScreen(f.Bottom, bottomEdge: true) - ToScreen(f.Y) : f.Height);
            Canvas.SetLeft(_frameTarget, fx + o.X);
            Canvas.SetTop(_frameTarget, ToScreen(fy) + o.Y);
            _frameTarget.RenderTransform = new RotateTransform { Angle = _selAngle * 180 / Math.PI };
            _frameTarget.Visibility = Visibility.Visible;
        }
        else _frameTarget.Visibility = Visibility.Collapsed;

        // Shapes and lines: a transparent outline as wide as the touch grab zone. Rebuilt only when one changes.
        var shapes = new List<(Stroke S, float Ox, float Oy)>();
        var key = new HashCode();
        key.Add(zoom); key.Add(o.X); key.Add(o.Y); key.Add(_gaps);
        foreach (var (owner, _, ox, oy) in InkOwners())
            foreach (var st in owner)
            {
                if (InkGeometry.IsHandwriting(st) || st.Tool == StrokeTool.Highlighter || st.Points.Count < 2) continue;
                shapes.Add((st, ox, oy));
                key.Add(st); key.Add(ox); key.Add(oy); key.Add(st.Points.Count);
                key.Add(st.Points[0].X); key.Add(st.Points[0].Y); key.Add(st.Points[^1].X); key.Add(st.Points[^1].Y);
            }
        // Don't swap targets out from under a finger mid-drag (a removed element can hand the contact back to the
        // ScrollViewer); EndInput redraws, which rebuilds them.
        if (_gesture is Gesture.Resize or Gesture.Rotate or Gesture.MoveSelection) return;
        var k = key.ToHashCode();
        if (k == _shapeTargetsKey && _shapeTargets.Children.Count == shapes.Count) return;
        _shapeTargetsKey = k;
        _shapeTargets.Children.Clear();
        var brush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var (st, ox, oy) in shapes)
        {
            var seg = new PolyLineSegment();
            foreach (var pt in st.Points.Skip(1)) seg.Points.Add(new Point(pt.X + ox + o.X, ToScreen(pt.Y + oy) + o.Y));
            var fig = new PathFigure { StartPoint = new Point(st.Points[0].X + ox + o.X, ToScreen(st.Points[0].Y + oy) + o.Y), IsFilled = false };
            fig.Segments.Add(seg);
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            _shapeTargets.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = geo, Stroke = brush, StrokeThickness = 2 * r, Tag = ShapeTargetTag,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY,
            });
        }
    }

    private static readonly object ShapeTargetTag = new();

    /// <summary>The selection is a single straight line: it gets a handle on each end instead of a frame.</summary>
    private bool IsLineSelection => _selection.Count == 1 && _selection[0].Stroke.Points.Count == 2;

    private (float X, float Y) OwnerOffset(List<Stroke> owner)
    {
        foreach (var o in InkOwners()) if (o.Owner == owner) return (o.Ox, o.Oy);
        return (0, 0);
    }

    /// <summary>Handle positions (column coordinates) for the current selection.</summary>
    private (float X, float Y)[] SelectionHandlePoints()
    {
        if (IsLineSelection)
        {
            var (owner, stroke, _) = _selection[0];
            var (ox, oy) = OwnerOffset(owner);
            return new[] { (stroke.Points[0].X + ox, stroke.Points[0].Y + oy), (stroke.Points[1].X + ox, stroke.Points[1].Y + oy) };
        }
        var f = SelectionFrameLocal();
        return FrameHandles(f).Select(h => InkGeometry.Rotate(h.X, h.Y, _selAngle)).ToArray();
    }

    /// <summary>
    /// The selection frame (padded) in the selection's own turned coordinates: column coordinates rotated by
    /// -_selAngle around the origin. Map points back with InkGeometry.Rotate(x, y, _selAngle).
    /// </summary>
    private RectF SelectionFrameLocal()
    {
        if (_selAngle == 0) return InkRenderer.SelectionFrame(SelectionBounds());
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        var offsets = InkOwners().ToDictionary(o => (object)o.Owner, o => (o.Ox, o.Oy));
        foreach (var (owner, st, _) in _selection)
        {
            var (ox, oy) = offsets.TryGetValue(owner, out var o) ? o : (0f, 0f);
            foreach (var pt in st.Points)
            {
                var (x, y) = InkGeometry.Rotate(pt.X + ox, pt.Y + oy, -_selAngle);
                minX = MathF.Min(minX, x - st.Width); maxX = MathF.Max(maxX, x + st.Width);
                minY = MathF.Min(minY, y - st.Width); maxY = MathF.Max(maxY, y + st.Width);
            }
        }
        if (minX > maxX) return default;
        return new RectF(minX, minY, maxX - minX, maxY - minY).Inflate(InkRenderer.SelectionPad);
    }

    /// <summary>Handle positions on a frame: top-left, top, top-right, right, bottom-right, bottom, bottom-left, left.</summary>
    private static (float X, float Y)[] FrameHandles(RectF f)
    {
        float cx = f.X + f.Width / 2, cy = f.Y + f.Height / 2;
        return new[] { (f.X, f.Y), (cx, f.Y), (f.Right, f.Y), (f.Right, cy), (f.Right, f.Bottom), (cx, f.Bottom), (f.X, f.Bottom), (f.X, cy) };
    }

    /// <summary>The frame's four corners in column coordinates (clockwise from top-left).</summary>
    private (float X, float Y)[] SelectionCorners()
    {
        var f = SelectionFrameLocal();
        return new (float X, float Y)[] { (f.X, f.Y), (f.Right, f.Y), (f.Right, f.Bottom), (f.X, f.Bottom) }
            .Select(c => InkGeometry.Rotate(c.X, c.Y, _selAngle)).ToArray();
    }

    /// <summary>Selects a shape or line that was just drawn, showing only its handles.</summary>
    private void SelectFreshShape(Stroke stroke)
    {
        ClearSelection();
        foreach (var (owner, view, _, _) in InkOwners())
        {
            if (!owner.Contains(stroke)) continue;
            _selection.Add((owner, stroke, view));
            _freshShape = true;
            break;
        }
        _overlay.Invalidate();
    }

    /// <summary>Column-unit gap between the frame's top edge and the rotate handle above it.</summary>
    private const float RotateHandleOffset = 36;

    /// <summary>The rotate handle above the selection frame (none for a single straight line: drag its ends).</summary>
    private (float X, float Y)? RotateHandlePoint()
    {
        if (_selection.Count == 0 || IsLineSelection) return null;
        var f = SelectionFrameLocal();
        return InkGeometry.Rotate(f.X + f.Width / 2, f.Y - RotateHandleOffset, _selAngle);
    }

    /// <summary>Turns the selection around its centre to follow the pointer (snapping to 15° steps).</summary>
    private void ApplyRotate(StrokePoint p)
    {
        var (cx, cy) = _rotateCenter;
        var total = InkGeometry.SnapAngle(_rotateBaseAngle + MathF.Atan2(p.Y - cy, p.X - cx) - _rotateStartAngle);
        var angle = total - _rotateBaseAngle;
        _selAngle = total;
        foreach (var (owner, stroke, pts, _, _) in _resizeSnapshot)
        {
            var (ox, oy) = _resizeOffsets.TryGetValue(owner, out var o) ? o : (0f, 0f);
            InkGeometry.RotateFrom(stroke, pts, cx - ox, cy - oy, angle);
        }
        foreach (var v in _resizeSnapshot.Select(x => x.View).OfType<InkBlockView>().Distinct()) v.Redraw();
    }

    private bool InsideSelectionFrame(float x, float y, float margin)
    {
        var (lx, ly) = InkGeometry.Rotate(x, y, -_selAngle);
        return SelectionFrameLocal().Inflate(margin).Contains(lx, ly);
    }

    /// <summary>Starts resizing (on a handle) or moving (inside the frame) the current selection.</summary>
    private bool TryBeginSelectionEdit(StrokePoint p, PointerDeviceType device = PointerDeviceType.Pen)
    {
        if (_selection.Count == 0) return false;
        // Generous grab zones for fingers and pens (screen size, so they don't shrink when zoomed in).
        var grab = (device == PointerDeviceType.Mouse ? 14f : 26f) / Math.Max(0.25f, _scroll.ZoomFactor);
        var handles = SelectionHandlePoints();
        var line = IsLineSelection;
        float D2((float X, float Y) h) => (h.X - p.X) * (h.X - p.X) + (h.Y - p.Y) * (h.Y - p.Y);
        if (RotateHandlePoint() is { } rot && D2(rot) <= grab * grab && handles.All(h => D2(rot) < D2(h)))
        {
            _gesture = Gesture.Rotate;
            _resizeOffsets = InkOwners().ToDictionary(o => (object)o.Owner, o => (o.Ox, o.Oy));
            _resizeSnapshot = _selection.Select(x => (x.Owner, x.Stroke, x.Stroke.Points.ToList(), x.Stroke.Width, x.View)).ToList();
            var f = SelectionFrameLocal();
            _rotateCenter = InkGeometry.Rotate(f.X + f.Width / 2, f.Y + f.Height / 2, _selAngle);
            _rotateBaseAngle = _selAngle;
            _rotateStartAngle = MathF.Atan2(p.Y - _rotateCenter.Y, p.X - _rotateCenter.X);
            return true;
        }
        for (int i = 0; i < handles.Length; i++)
        {
            var (hx, hy) = handles[i];
            if ((hx - p.X) * (hx - p.X) + (hy - p.Y) * (hy - p.Y) > grab * grab) continue;
            _gesture = Gesture.Resize;
            _resizeOffsets = InkOwners().ToDictionary(o => (object)o.Owner, o => (o.Ox, o.Oy));
            _resizeSnapshot = _selection.Select(x => (x.Owner, x.Stroke, x.Stroke.Points.ToList(), x.Stroke.Width, x.View)).ToList();
            if (line)
            {
                _resizeHandle = LineEndHandle + i;
                return true;
            }
            _resizeHandle = i;
            _resizeGrab = handles[i];
            _resizeAnchor = handles[(i + 4) % 8];
            return true;
        }
        if (_freshShape) return false; // a fresh shape only takes its handles; elsewhere the pen keeps drawing

        var inside = line
            ? InkGeometry.HitTest(_selection[0].Stroke, p.X - OwnerOffset(_selection[0].Owner).X, p.Y - OwnerOffset(_selection[0].Owner).Y, grab * 0.75f)
            : InsideSelectionFrame(p.X, p.Y, 6);
        if (inside)
        {
            _gesture = Gesture.MoveSelection;
            _moveDx = _moveDy = 0;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The input layer hides blocks from the pen, so tell them when it hovers over them: drawing areas show their +,
    /// and every block shows its grip (which may sit just left of the block, hence the extra room on that side).
    /// </summary>
    private void UpdateInkHover(StrokePoint? p)
    {
        // Blocks are stacked in one panel, so their offsets in it are enough (cheaper than a transform per block per move).
        var origin = p is null ? default : _blocksPanel.TransformToVisual(_column).TransformPoint(default);
        var hoverY = p is { } at ? ToScreen(at.Y) : 0; // the blocks' offsets are where they are on screen
        foreach (var v in _views)
        {
            var hovered = false;
            var inside = false;
            if (p is { } q)
            {
                var el = v.Element;
                var o = el.ActualOffset;
                double left = origin.X + o.X, top = origin.Y + o.Y;
                var inRow = hoverY >= top && hoverY <= top + el.ActualHeight;
                inside = inRow && q.X >= left && q.X <= left + el.ActualWidth;
                hovered = inRow && q.X >= left - 32 && q.X <= left + el.ActualWidth;
            }
            v.Handle.SetEditorHover(hovered);
            if (v is InkBlockView ink) ink.SetHovered(inside);
        }
        UpdateAreaHover(p);
    }

    private Action? FooterActionAt(StrokePoint p)
    {
        var y = ToScreen(p.Y);
        foreach (var v in _views.OfType<InkBlockView>())
        {
            var r = BoundsOnScreen(v);
            if (y < r.Top - 32 || y > r.Bottom) continue; // the combine bar sits just above the area
            if (v.FooterActionAt(new Point(p.X - r.Left, y - r.Top)) is { } a) return a;
        }
        return null;
    }

    /// <summary>Ink drawn on an imported PDF page keeps its real colour in dark mode (the page stays white).</summary>
    private bool StartsOnLightBackground(StrokePoint p)
    {
        if (Tools.WriteOverText) return false;
        var places = BlockBounds();
        for (var i = 0; i < _views.Count; i++)
        {
            if (_views[i] is not InkBlockView v) continue;
            var r = places[i];
            if (p.Y >= r.Top && p.Y <= r.Bottom) return !v.AdaptsInkAt((float)(p.X - r.Left), (float)(p.Y - r.Top));
        }
        return false;
    }

    private void ContinueInput(PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.None || e.Pointer.PointerId != _pointerId) return;
        if (_gesture == Gesture.AreaEdge)
        {
            DragAreaEdge(e.GetCurrentPoint(_column).Position.Y);
            return;
        }
        if (_gesture == Gesture.PageSize)
        {
            ContinuePageSizeDrag(e.GetCurrentPoint(_column).Position);
            return;
        }
        if (_gesture == Gesture.BlockDrag)
        {
            var at = e.GetCurrentPoint(_column).Position;
            if (!_penGripMoved && _penGripView is not null && (Math.Abs(at.X - _penGripStart.X) >= 6 || Math.Abs(at.Y - _penGripStart.Y) >= 6))
            {
                _penGripMoved = true;
                BeginBlockDrag(_penGripView);
            }
            if (_penGripMoved) DragBlockTo(at.Y, e.GetCurrentPoint(_scroll).Position.Y);
            return;
        }
        var liveBefore = _live.Count;
        var points = e.GetIntermediatePoints(_column);
        for (int i = points.Count - 1; i >= 0; i--) // oldest first
        {
            var pp = points[i];
            var p = ToPoint(pp);
            switch (_gesture)
            {
                case Gesture.Stroke:
                    {
                        // Page view: a stroke belongs to the page it started on. Past its end the pen writes nothing.
                        p = StrokePointAt(pp);
                        if (_strokePage >= 0 && (p.Y < _strokeTop || p.Y > _strokeEnd)) break;
                        var last = _live[^1];
                        if ((p.X - last.X) * (p.X - last.X) + (p.Y - last.Y) * (p.Y - last.Y) >= 0.25f) _live.Add(p);
                        break;
                    }
                case Gesture.Lasso:
                    if (!_rectSelect) _live.Add(p);
                    break;
                case Gesture.Erase:
                    if (ZoneAt(pp) == PageZone.Content) EraseAt(p);
                    break;
            }
        }
        var cur = e.GetCurrentPoint(_column);
        var cp = ToPoint(cur);

        // Holding the pen button mid-stroke turns the stroke into a straight line from where it started.
        if (_gesture == Gesture.Stroke && _liveStroke is not null && e.Pointer.PointerDeviceType == PointerDeviceType.Pen
            && cur.Properties.IsBarrelButtonPressed && Tools.PenButton == PenButtonAction.StraightLine)
        {
            _gesture = Gesture.Shape;
            _shapeKind = ShapeKind.Line;
            _liveStroke.Uniform = true;
        }

        switch (_gesture)
        {
            case Gesture.Shape:
                {
                    _live.Clear();
                    var sp = StrokePointAt(cur);
                    float ex = sp.X, ey = OnStrokePage(sp.Y);
                    // Lines and arrows snap to horizontal, vertical or 45° when drawn close to one.
                    if (_shapeKind is ShapeKind.Line or ShapeKind.Arrow)
                        (ex, ey) = InkGeometry.SnapLineEnd(_shapeStart.X, _shapeStart.Y, ex, ey);
                    _live.AddRange(InkGeometry.Shape(_shapeKind, _shapeStart.X, _shapeStart.Y, ex, OnStrokePage(ey)).Select(q => q with { Y = OnStrokePage(q.Y) }));
                    break;
                }
            case Gesture.Lasso when _rectSelect:
                _live.Clear();
                _live.AddRange(InkGeometry.Shape(ShapeKind.Rectangle, _shapeStart.X, _shapeStart.Y, cp.X, cp.Y));
                break;
            case Gesture.MoveSelection:
                {
                    var dx = (float)(cp.X - _lastPoint.X);
                    var dy = (float)(cp.Y - _lastPoint.Y);
                    foreach (var (_, s, _) in _selection) InkGeometry.Translate(s, dx, dy);
                    _moveDx += dx; _moveDy += dy;
                    foreach (var v in _selection.Select(x => x.View).OfType<InkBlockView>().Distinct()) v.Redraw();
                    break;
                }
            case Gesture.Resize:
                ApplyResize(cp, e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift));
                break;
            case Gesture.Rotate:
                ApplyRotate(cp);
                break;
        }
        _lastPoint = new Point(cp.X, cp.Y);
        e.Handled = true;
        if (_borderGroups is not null && UpdateInkBorder()) { _overlay.Invalidate(); return; }
        // Plain writing only adds segments at the end of the live stroke: redraw just the box around them instead of the
        // whole page of ink, many times a second. Everything else (shapes, lasso, erasing, moving) redraws it all.
        if (_gesture == Gesture.Stroke && _liveStroke is not null && liveBefore > 0)
        {
            if (_live.Count > liveBefore) InvalidateLive(liveBefore - 1);
        }
        else _overlay.Invalidate();
    }

    // =====================================================================================  the outline while writing over text

    /// <summary>Groups of blocks joined by writing over text, taken when a write-over stroke starts (null otherwise).</summary>
    private int[]? _borderGroups;

    /// <summary>Starts outlining the text under the pen, when the pen writes over text.</summary>
    private void BeginInkBorder()
    {
        _borderGroups = null;
        if (!Tools.WriteOverText || _page is null || _gesture is not (Gesture.Stroke or Gesture.Shape)) return;
        ReconcileInk(force: true);
        if (_inkAnchors.Layout is not { Count: > 0 } slots || slots.Count != _views.Count) return;
        _borderGroups = _inkAnchors.Groups(_page.Annotations, slots, JoinFlags());
        _inkBorderTimer.Stop();
        UpdateInkBorder();
    }

    /// <summary>
    /// Outlines the blocks the live stroke is over: the block it started on, any block it has reached well into
    /// (crossing into the next block joins the two), and blocks already joined to those by earlier writing.
    /// Stops at drawing areas and at the page title. Returns true if the outline changed.
    /// </summary>
    private bool UpdateInkBorder()
    {
        if (_borderGroups is not { } groups || _inkAnchors.Layout is not { } layout || layout.Count != groups.Length || _live.Count == 0)
            return false;
        var slots = layout.Select(x => x.Slot).ToList();
        var start = TextInkAnchors.Locate(new Stroke { Points = { _live[0] } }, slots);
        if (start < 0 || !layout[start].Linkable) return SetInkBorder(null);
        float top = float.MaxValue, bottom = float.MinValue;
        foreach (var p in _live) { top = MathF.Min(top, p.Y); bottom = MathF.Max(bottom, p.Y); }
        int first = start, last = start;
        if (TextInkAnchors.Reach(top, bottom, slots) is { } reach)
        {
            // Only blocks next to each other count, up to a drawing area.
            for (int i = start - 1; i >= reach.First && layout[i].Linkable; i--) first = i;
            for (int i = start + 1; i <= reach.Last && layout[i].Linkable; i++) last = i;
        }
        return SetInkBorder(TextInkAnchors.Extend(groups, first, last));
    }

    private bool SetInkBorder((int First, int Last)? border)
    {
        if (_inkBorder == border) return false;
        _inkBorder = border;
        _overlay.Invalidate();
        return true;
    }

    /// <summary>Which blocks have their writing area stretched over the next block by hand, in page order.</summary>
    private List<bool> JoinFlags() => _views.Select(v => v.Block.JoinNext).ToList();

    /// <summary>The writing areas on the page (first and last block index of each), worked out again after each edit.</summary>
    private List<(int First, int Last)> InkAreas()
    {
        if (_page is null) return new();
        var key = (_areaVersion, _page.Annotations.Count, _views.Count);
        if (_areaCache is { } c && (c.Version, c.Ink, c.Blocks) == key) return c.Areas;
        if (_page.Annotations.Count == 0 && !_views.Any(v => v.Block.JoinNext))
        {
            _areaCache = (key.Item1, key.Item2, key.Item3, new());
            return _areaCache.Value.Areas;
        }
        if (CurrentSlots() is not { } slots) return _areaCache?.Areas ?? new();
        var areas = TextInkAnchors.Areas(_inkAnchors.Groups(_page.Annotations, slots, JoinFlags()));
        _areaCache = (key.Item1, key.Item2, key.Item3, areas);
        return areas;
    }

    /// <summary>Top and bottom (column coordinates) of the outline round blocks first..last.</summary>
    private static (double Top, double Bottom) OutlineSpan(List<AnchorSlot> slots, int first, int last)
    {
        const double outside = 2; // a little beyond the blocks' edges, short of the 4 DIP padding round the next block's text
        return (slots[first].Slot.Top - outside, slots[last].Slot.Bottom + outside);
    }

    /// <summary>Left and right (column coordinates) of outlines: the window's width, at most <see cref="OverlayBleed"/> past the column.</summary>
    private (double Left, double Right)? OutlineWidth()
    {
        Rect view;
        try { view = _scroll.TransformToVisual(_column).TransformBounds(new Rect(0, 0, _scroll.ViewportWidth, _scroll.ViewportHeight)); }
        catch { return null; }
        var inset = 6 / Math.Max(0.25f, _scroll.ZoomFactor);
        var beside = _paged ? PageLayout.SheetMarginX - 6 : OverlayBleed - 2; // on the paper
        var left = Math.Max(view.Left + inset, -beside);
        var right = Math.Min(view.Right - inset, _column.ActualWidth + beside);
        return right > left ? (left, right) : null;
    }

    /// <summary>
    /// The outline round a writing area. It only shows while the pointer is over the area (or the pen is writing in
    /// it, or it's being dragged or stretched), and then only as a faint, see-through line. The edge under the
    /// pointer gets a small handle to show it can be dragged.
    /// </summary>
    private void DrawInkBorder(Microsoft.Graphics.Canvas.CanvasDrawingSession ds)
    {
        (int First, int Last)? range = _edgeDrag is { } d
            ? (d.Top ? d.Target : d.First, d.Top ? d.Last : d.Target)
            : _inkBorder ?? (_hoverArea is { } h && InkAreas().Contains(h) ? h : null);
        if (range is not { } b || CurrentSlots() is not { } slots || b.First < 0 || b.Last >= slots.Count || b.First > b.Last) return;
        if (OutlineWidth() is not (var left, var right)) return;
        var zoom = Math.Max(0.25f, _scroll.ZoomFactor);
        var (top, bottom) = OutlineSpan(slots, b.First, b.Last);
        var line = Microsoft.UI.ColorHelper.FromArgb(0x47, 0x80, 0x80, 0x80); // neutral grey, reads on light and dark pages
        var strong = Microsoft.UI.ColorHelper.FromArgb(0x8C, 0x80, 0x80, 0x80);
        ds.DrawRoundedRectangle(new Rect(left, top, right - left, bottom - top), 6, 6, line, 1f / zoom);

        // Edge handles: on the edge being dragged, or the one under the pointer.
        var edge = _edgeDrag is { } dd ? (dd.Top ? 1 : 2) : _inkBorder is null ? _hoverEdge : 0;
        if (edge == 0) return;
        var y = edge == 1 ? top : bottom;
        ds.DrawLine((float)left + 6, (float)y, (float)right - 6, (float)y, strong, 1.5f / zoom);
        var mid = (left + right) / 2;
        ds.FillRoundedRectangle(new Rect(mid - 14, y - 2, 28, 4), 2, 2, strong);
    }

    /// <summary>How close (DIPs) the pointer has to be to an area's edge to drag it.</summary>
    private double EdgeGrab => 5 / Math.Max(0.25f, _scroll.ZoomFactor);

    /// <summary>Tracks which writing area the pointer is over (and whether it's on an edge), for the outline.</summary>
    private void UpdateAreaHover(StrokePoint? p)
    {
        if (_edgeDrag is not null) return;
        (int First, int Last)? hover = null;
        var edge = 0;
        if (p is { } q && InkAreas() is { Count: > 0 } areas && CurrentSlots() is { } slots && slots.Count == _views.Count)
        {
            var grab = EdgeGrab;
            foreach (var a in areas)
            {
                if (a.Last >= slots.Count) continue;
                var (top, bottom) = OutlineSpan(slots, a.First, a.Last);
                if (q.Y < top - grab || q.Y > bottom + grab) continue;
                hover = a;
                edge = Math.Abs(q.Y - top) <= grab ? 1 : Math.Abs(q.Y - bottom) <= grab ? 2 : 0;
                break;
            }
        }
        if (hover == _hoverArea && edge == _hoverEdge) return;
        _hoverArea = hover;
        _hoverEdge = edge;
        _overlay.Invalidate();
        SyncEdgeTargets();
    }

    /// <summary>
    /// The edge a pen press starts dragging (true: top), or null. A pen near an edge is often just writing the next
    /// line, so over the text it takes the small handle in the middle of the edge; beside the column, anywhere on it.
    /// </summary>
    private bool? PenAreaEdgeAt(StrokePoint p)
    {
        UpdateAreaHover(p);
        if (_hoverEdge == 0 || _hoverArea is null || OutlineWidth() is not (var left, var right)) return null;
        var mid = (left + right) / 2;
        var onHandle = Math.Abs(p.X - mid) <= 24;
        var besideColumn = p.X < 0 || p.X > _column.ActualWidth;
        return onHandle || besideColumn ? _hoverEdge == 1 : null;
    }

    /// <summary>Starts dragging the top or bottom edge of the hovered writing area.</summary>
    private void BeginAreaEdge(bool top)
    {
        if (_page is null || _hoverArea is not { } a || CurrentSlots() is not { } slots || a.Last >= slots.Count) return;
        // Groups from the ink alone: the edge can't be pulled through writing that joins two blocks.
        var inkGroups = _inkAnchors.Groups(_page.Annotations, slots);
        var stops = TextInkAnchors.EdgeStops(slots, inkGroups, a.First, a.Last, top);
        _edgeDrag = new EdgeDrag(a.First, a.Last, top, stops, top ? a.First : a.Last);
        _inkBorderTimer.Stop();
        _overlay.Invalidate();
    }

    /// <summary>Moves the dragged edge to the block edge nearest <paramref name="y"/> (column coordinates) that it can stop at.</summary>
    private void DragAreaEdge(double y)
    {
        if (_edgeDrag is not { } d || CurrentSlots() is not { } slots) return;
        y = ToFlow(y);
        var best = d.Target;
        var bestDistance = double.MaxValue;
        foreach (var k in d.Stops)
        {
            if (k >= slots.Count) continue;
            var edgeY = d.Top ? slots[k].Slot.Top : slots[k].Slot.Bottom;
            var dist = Math.Abs(edgeY - y);
            if (dist < bestDistance) { bestDistance = dist; best = k; }
        }
        if (best == d.Target) return;
        _edgeDrag = d with { Target = best };
        _overlay.Invalidate();
    }

    /// <summary>Lets go of the dragged edge: the area now covers the blocks up to it (one undo step).</summary>
    private void EndAreaEdge()
    {
        var d = _edgeDrag;
        _edgeDrag = null;
        _overlay.Invalidate();
        if (d is null) return;
        int newFirst = d.Top ? d.Target : d.First, newLast = d.Top ? d.Last : d.Target;
        if ((newFirst, newLast) == (d.First, d.Last) || newLast >= _views.Count) return;
        var blocks = _views.Select(v => v.Block).ToList();
        var before = blocks.Select(b => b.JoinNext).ToList();
        // Blocks inside the new edge join their neighbour below; at and past it they let go.
        if (d.Top)
            for (int i = Math.Min(d.First, newFirst); i < Math.Max(d.First, newFirst); i++) blocks[i].JoinNext = i >= newFirst;
        else
            for (int i = Math.Min(d.Last, newLast); i < Math.Max(d.Last, newLast); i++) blocks[i].JoinNext = i < newLast;
        var after = blocks.Select(b => b.JoinNext).ToList();
        void Set(List<bool> flags)
        {
            for (int i = 0; i < blocks.Count; i++) blocks[i].JoinNext = flags[i];
            MarkDirty();
            _overlay.Invalidate();
        }
        Set(after);
        _hoverArea = (newFirst, newLast);
        Undo.Push(() => Set(before), () => Set(after));
        FocusInk();
    }

    /// <summary>Puts the mouse and touch targets for dragging edges over the hovered area's top and bottom.</summary>
    private void SyncEdgeTargets()
    {
        void Hide(AreaEdgeTarget t) { if (t.Visibility != Visibility.Collapsed) t.Visibility = Visibility.Collapsed; }
        if (_hoverArea is not { } a || Tools.DrawWithMouseAndTouch || CurrentSlots() is not { } slots || a.Last >= slots.Count
            || OutlineWidth() is not (var left, var right))
        {
            if (_edgeDrag is null) { Hide(_topEdgeTarget); Hide(_bottomEdgeTarget); }
            return;
        }
        var (top, bottom) = OutlineSpan(slots, a.First, a.Last);
        var grab = EdgeGrab;
        foreach (var (t, y) in new[] { (_topEdgeTarget, ToScreen(top + 2) - 2), (_bottomEdgeTarget, ToScreen(bottom - 2, bottomEdge: true) + 2) })
        {
            t.Width = right - left;
            t.Height = 2 * grab;
            Canvas.SetLeft(t, left);
            Canvas.SetTop(t, y - grab - _column.Padding.Top);
            t.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Keeps one grip beside each writing area, always showing, that drags the whole area (writing and text).</summary>
    private void SyncAreaGrips()
    {
        var areas = InkAreas();
        var slots = areas.Count > 0 ? CurrentSlots() : null;
        var keep = new HashSet<IBlockView>();
        if (slots is not null && slots.Count == _views.Count)
            foreach (var a in areas)
            {
                if (a.Last >= _views.Count) continue;
                var view = _views[a.First];
                keep.Add(view);
                if (!_areaGrips.TryGetValue(view, out var grip))
                {
                    grip = new BlockHandle(view, this)
                    {
                        AlwaysVisible = true,
                        GlyphBrush = Palette.Get("AccentTextFillColorPrimaryBrush"),
                        Description = "Drag to move this writing and its text · Click for options",
                    };
                    _areaGrips[view] = grip;
                    _areaLayer.Children.Add(grip);
                }
                // Left of the blocks' own grips, level with the first block's.
                var x = -30.0;
                var y = ToScreen(slots[a.First].Slot.Top) - _column.Padding.Top + 6;
                if (Canvas.GetLeft(grip) != x) Canvas.SetLeft(grip, x);
                if (Math.Abs(Canvas.GetTop(grip) - y) > 0.25) Canvas.SetTop(grip, y);
            }
        foreach (var gone in _areaGrips.Keys.Where(v => !keep.Contains(v)).ToList())
        {
            _areaLayer.Children.Remove(_areaGrips[gone]);
            _areaGrips.Remove(gone);
        }
    }

    /// <summary>A strip over a writing area's top or bottom edge that the mouse or a finger drags to stretch the area.</summary>
    private sealed class AreaEdgeTarget : Grid
    {
        private readonly PageEditor _editor;
        private readonly bool _top;
        private uint? _pointer;

        public AreaEdgeTarget(PageEditor editor, bool top)
        {
            _editor = editor;
            _top = top;
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            Visibility = Visibility.Collapsed;
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
            // A finger drags the edge instead of panning the page.
            ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
            AutomationProperties.SetName(this, top ? "Drag to stretch the writing area up" : "Drag to stretch the writing area down");
            PointerPressed += (_, e) =>
            {
                if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen) return; // the pen goes through the input layer
                if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                _pointer = e.Pointer.PointerId;
                CapturePointer(e.Pointer);
                _editor.BeginAreaEdge(_top);
                e.Handled = true;
            };
            PointerMoved += (_, e) =>
            {
                if (_pointer != e.Pointer.PointerId) return;
                _editor.DragAreaEdge(e.GetCurrentPoint(_editor._column).Position.Y);
                e.Handled = true;
            };
            PointerReleased += (_, e) => Finish(e);
            PointerCanceled += (_, e) => Finish(e);
            PointerCaptureLost += (_, e) => Finish(e);
        }

        private void Finish(PointerRoutedEventArgs e)
        {
            if (_pointer != e.Pointer.PointerId) return;
            _pointer = null;
            ReleasePointerCaptures();
            _editor.EndAreaEdge();
            _editor.SyncEdgeTargets();
            e.Handled = true;
        }
    }

    /// <summary>Redraws only the overlay area covering the live stroke from point <paramref name="from"/> on.</summary>
    private void InvalidateLive(int from)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = from; i < _live.Count; i++)
        {
            var p = _live[i];
            minX = MathF.Min(minX, p.X); minY = MathF.Min(minY, p.Y);
            maxX = MathF.Max(maxX, p.X); maxY = MathF.Max(maxY, p.Y);
        }
        Point o;
        try { o = _column.TransformToVisual(_overlay).TransformPoint(new Point(0, 0)); }
        catch { _overlay.Invalidate(); return; }
        if (from >= _live.Count || _liveStroke is null) return;
        // The widest a pressure stroke gets is twice its nominal width (half of that each side), plus antialiasing.
        var pad = _liveStroke.Width + 3;
        if (_strokePage >= 0) o.Y += _strokeShift; // where its page is on screen
        // The overlay only takes a region inside itself: a stroke running off the page's edge would be refused
        // ("The parameter is incorrect"), so clip to the overlay first.
        double left = Math.Max(0, minX - pad + o.X), top = Math.Max(0, minY - pad + o.Y);
        double right = Math.Min(_overlay.ActualWidth, maxX + pad + o.X), bottom = Math.Min(_overlay.ActualHeight, maxY + pad + o.Y);
        if (!(right > left && bottom > top) || !double.IsFinite(right - left) || !double.IsFinite(bottom - top)) return;
        try { _overlay.Invalidate(new Rect(left, top, right - left, bottom - top)); }
        catch (ArgumentException) { _overlay.Invalidate(); }
    }

    /// <summary>Scales the selection from the handle opposite the one being dragged (corners scale both ways; Shift keeps proportions).</summary>
    private void ApplyResize(StrokePoint p, bool keepProportions = false)
    {
        if (_resizeHandle >= LineEndHandle)
        {
            // Drag one end of a straight line; the other end stays put.
            var (owner, stroke, pts, _, view) = _resizeSnapshot[0];
            var (lox, loy) = _resizeOffsets.TryGetValue(owner, out var lo) ? lo : (0f, 0f);
            var moved = new List<StrokePoint>(pts);
            var idx = _resizeHandle - LineEndHandle;
            moved[idx] = moved[idx] with { X = p.X - lox, Y = p.Y - loy };
            stroke.Points = moved;
            view?.Redraw();
            return;
        }
        // Work in the frame's own (turned) axes, relative to the anchor handle.
        var (ax, ay) = _resizeAnchor;
        var (gx, gy) = InkGeometry.Rotate(_resizeGrab.X - ax, _resizeGrab.Y - ay, -_selAngle);
        var (px, py) = InkGeometry.Rotate(p.X - ax, p.Y - ay, -_selAngle);
        float sx = 1, sy = 1;
        if (_resizeHandle % 2 == 0 && !keepProportions)
        {
            // Corners stretch width and height independently.
            sx = Math.Abs(gx) > 1 ? px / gx : 1;
            sy = Math.Abs(gy) > 1 ? py / gy : 1;
        }
        else if (_resizeHandle % 2 == 0)
        {
            // Shift held: keep the proportions.
            var v0 = new Vector2(gx, gy);
            var v = new Vector2(px, py);
            sx = sy = v0.LengthSquared() > 1 ? Vector2.Dot(v, v0) / v0.LengthSquared() : 1;
        }
        else if (_resizeHandle is 1 or 5)
        {
            sy = Math.Abs(gy) > 1 ? py / gy : 1;
        }
        else
        {
            sx = Math.Abs(gx) > 1 ? px / gx : 1;
        }
        sx = Math.Clamp(sx, 0.05f, 20f);
        sy = Math.Clamp(sy, 0.05f, 20f);
        var widthScale = MathF.Sqrt(sx * sy);
        foreach (var (owner, stroke, pts, width, _) in _resizeSnapshot)
        {
            var (ox, oy) = _resizeOffsets.TryGetValue(owner, out var o) ? o : (0f, 0f);
            InkGeometry.ScaleFromRotated(stroke, pts, ax - ox, ay - oy, sx, sy, _selAngle);
            stroke.Width = Math.Max(0.3f, width * widthScale);
        }
        foreach (var v in _resizeSnapshot.Select(x => x.View).OfType<InkBlockView>().Distinct()) v.Redraw();
    }

    private void EndInput(PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.None || e.Pointer.PointerId != _pointerId) return;
        var gesture = _gesture;
        _gesture = Gesture.None;
        _inputLayer.ReleasePointerCapture(e.Pointer);
        if (_scrollLocked)
        {
            _scroll.VerticalScrollMode = ScrollMode.Auto;
            _scroll.HorizontalScrollMode = ScrollMode.Auto;
            _scrollLocked = false;
        }

        switch (gesture)
        {
            case Gesture.AreaEdge:
                EndAreaEdge();
                break;
            case Gesture.PageSize:
                EndPageSizeDrag();
                break;
            case Gesture.BlockDrag:
                if (_penGripMoved) EndBlockDrag();
                else if (_penGripView is { } tapped && IndexOf(tapped) >= 0) ShowBlockMenu(tapped, tapped.Handle); // a tap on the grip
                _penGripView = null;
                _penGripMoved = false;
                break;
            case Gesture.Stroke:
            case Gesture.Shape:
                if (_liveStroke is not null && _live.Count > 0)
                {
                    _liveStroke.Points = gesture == Gesture.Stroke ? InkGeometry.Simplify(_live, 0.5f) : new List<StrokePoint>(_live);
                    CommitStroke(_liveStroke);
                    if (gesture == Gesture.Shape && _live.Count >= 2) SelectFreshShape(_liveStroke);
                }
                break;
            case Gesture.Erase:
                if (_erased.Count > 0)
                {
                    var erased = _erased.OrderBy(x => x.Index).ToList();
                    Undo.Push(
                        () => { foreach (var x in erased) x.Owner.Insert(Math.Min(x.Index, x.Owner.Count), x.Stroke); RedrawAll(erased.Select(x => x.View)); },
                        () => { foreach (var x in erased) x.Owner.Remove(x.Stroke); RedrawAll(erased.Select(x => x.View)); });
                    MarkDirty();
                    _erased.Clear();
                }
                break;
            case Gesture.Lasso:
                if (_mouseRectFromSpacer && IsTap(_live))
                {
                    _mouseRectFromSpacer = false;
                    FocusEndOfPage(); // the click the spacer's Tapped handler would have handled
                    break;
                }
                _mouseRectFromSpacer = false;
                if (IsTap(_live))
                {
                    // A tap with the select tool picks up the single object under the pen.
                    var tapHit = HitStroke(_live[0], 14f / Math.Max(0.25f, _scroll.ZoomFactor));
                    if (tapHit is not null) SelectAround(tapHit.Value);
                    break;
                }
                SelectInLasso(_live.ToList());
                if (_selection.Count > 0)
                {
                    ShowSelectionMenu();
                }
                break;
            case Gesture.MoveSelection:
                _selectionTouchedAt = Environment.TickCount64;
                if (_moveDx != 0 || _moveDy != 0)
                {
                    var moved = _selection.ToList();
                    float dx = _moveDx, dy = _moveDy;
                    var movedInk = moved.Select(m => (m.Owner, m.Stroke)).ToList();
                    RelocateInk(movedInk);
                    Undo.Push(
                        () => { foreach (var x in moved) InkGeometry.Translate(x.Stroke, -dx, -dy); RelocateInk(movedInk); RedrawAll(moved.Select(m => m.View)); },
                        () => { foreach (var x in moved) InkGeometry.Translate(x.Stroke, dx, dy); RelocateInk(movedInk); RedrawAll(moved.Select(m => m.View)); });
                    foreach (var v in moved.Select(m => m.View).OfType<InkBlockView>().Distinct()) v.GrowToFit(40);
                    MarkDirty();
                }
                else
                {
                    // A tap on the selection (or on ink with a finger or mouse) opens its menu.
                    ShowSelectionMenu();
                }
                break;
            case Gesture.Resize:
            case Gesture.Rotate:
                {
                    _selectionTouchedAt = Environment.TickCount64;
                    var before = _resizeSnapshot;
                    var after = before.Select(x => (x.Owner, x.Stroke, Points: x.Stroke.Points.ToList(), x.Stroke.Width, x.View)).ToList();
                    var angleBefore = gesture == Gesture.Rotate ? _rotateBaseAngle : _selAngle;
                    var angleAfter = _selAngle;
                    void Apply(List<(List<Stroke> Owner, Stroke Stroke, List<StrokePoint> Points, float Width, InkBlockView? View)> state, float angle)
                    {
                        foreach (var x in state) { x.Stroke.Points = new List<StrokePoint>(x.Points); x.Stroke.Width = x.Width; }
                        // Turn the frame back too, if the same ink is still selected.
                        if (_selection.Count == state.Count && _selection.All(sel => state.Any(x => x.Stroke == sel.Stroke))) _selAngle = angle;
                        RelocateInk(state.Select(x => (x.Owner, x.Stroke)));
                        RedrawAll(state.Select(x => x.View));
                    }
                    RelocateInk(after.Select(x => (x.Owner, x.Stroke)));
                    Undo.Push(() => Apply(before, angleBefore), () => Apply(after, angleAfter));
                    foreach (var v in after.Select(m => m.View).OfType<InkBlockView>().Distinct()) v.GrowToFit(40);
                    _resizeSnapshot = new();
                    MarkDirty();
                    break;
                }
        }
        _live.Clear();
        _liveStroke = null;
        _strokePage = -1;
        if (_sheetsWaiting) { _sheetsWaiting = false; QueuePlaceDividers(); }
        _borderGroups = null;
        if (_inkBorder is not null && _dragGroup is null) _inkBorderTimer.Start();
        _overlay.Invalidate();
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Pen) SetInputLayer(false);
    }

    private static bool IsTap(IReadOnlyList<StrokePoint> pts)
    {
        if (pts.Count == 0) return false;
        var b = InkGeometry.Bounds(new Stroke { Points = pts.ToList() });
        return b.Width < 6 && b.Height < 6;
    }

    private Point ColumnToInputLayer(float x, float y) =>
        _column.TransformToVisual(_inputLayer).TransformPoint(new Point(x, ToScreen(y)));

    private static float PressureOf(PointerPoint pp) => pp.PointerDeviceType == PointerDeviceType.Pen ? pp.Properties.Pressure : 0.5f;

    /// <summary>A pointer over the column, in flow coordinates.</summary>
    private StrokePoint ToPoint(PointerPoint pp) => new((float)pp.Position.X, (float)ToFlow(pp.Position.Y), PressureOf(pp));

    /// <summary>A pointer position while a stroke or shape is drawn: on the page it started on, even past that page's end.</summary>
    private StrokePoint StrokePointAt(PointerPoint pp) =>
        _strokePage < 0 ? ToPoint(pp) : new((float)pp.Position.X, (float)(pp.Position.Y - _strokeShift), PressureOf(pp));

    /// <summary>Keeps a shape on the page it was started on.</summary>
    private float OnStrokePage(float y) => _strokePage < 0 ? y : (float)Math.Clamp(y, _strokeTop, Math.Max(_strokeTop, _strokeEnd));

    /// <summary>Notes the page a stroke starts on, so it stays there.</summary>
    private void BeginOnPage(PointerPoint pp)
    {
        _strokePage = -1;
        if (_gaps is not { } gaps) return;
        var (page, _, zone) = gaps.Locate(pp.Position.Y);
        _strokePage = page;
        _strokeShift = gaps.Shift(page);
        _strokeTop = page == 0 ? -1e6 : gaps.Page(page).Start + 1;
        // Writing over text keeps to the text (below it, on every page but the last, are the next page's blocks).
        var overText = Tools.WriteOverText && zone == PageZone.Content && page < gaps.LastPage;
        _strokeEnd = Math.Max(_strokeTop, (overText ? gaps.Page(page).End : gaps.WritableEnd(page)) - 2);
    }

    private double ToFlow(double y) => _gaps is { } gaps ? gaps.Locate(y).Flow : y;

    private double ToScreen(double y, bool bottomEdge = false) => _gaps is { } gaps ? gaps.ToScreen(y, bottomEdge) : y;

    /// <summary>What's under the pointer in page view. The last page's empty paper counts as content: the column just goes on there.</summary>
    private PageZone ZoneAt(PointerPoint pp)
    {
        if (_gaps is not { } gaps) return PageZone.Content;
        var (page, _, zone) = gaps.Locate(pp.Position.Y);
        return page == gaps.LastPage && zone == PageZone.Blank ? PageZone.Content : zone;
    }

    private StrokePoint? HoverPoint(PointerPoint pp) => ZoneAt(pp) == PageZone.Content ? ToPoint(pp) : null;

    private static double FlowHeight(IBlockView v) => v is InkBlockView ink ? ink.FlowHeight : v.Element.ActualHeight;

    /// <summary>Where an element is in the column on screen, page view's gaps included.</summary>
    private Rect BoundsOnScreen(FrameworkElement el) =>
        el.TransformToVisual(_column).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));

    /// <summary>Where an element is in the column (flow coordinates).</summary>
    private Rect BoundsInColumn(FrameworkElement el)
    {
        if (_gaps is null) return BoundsOnScreen(el);
        if (el is IBlockView view && _views.IndexOf(view) is >= 0 and var i) return BlockBounds()[i];
        var r = BoundsOnScreen(el);
        return new Rect(r.X, ToFlow(r.Y), r.Width, r.Height);
    }

    /// <summary>Where every block is in the column (flow coordinates), in page order.</summary>
    private List<Rect> BlockBounds()
    {
        if (_gaps is null) return _views.Select(v => BoundsOnScreen(v.Element)).ToList();
        // From the blocks' own heights, so it's right while the gaps are still catching up with a change.
        var places = new List<Rect>(_views.Count);
        var y = BoundsOnScreen(_blocksPanel).Y;
        foreach (var v in _views)
        {
            var el = v.Element;
            var m = el.Margin;
            var h = FlowHeight(v);
            places.Add(new Rect(m.Left, y + m.Top, el.ActualWidth, h));
            if (el.Visibility == Visibility.Visible) y += m.Top + h + m.Bottom;
        }
        return places;
    }

    /// <summary>
    /// The tallest a drawing area can get without its empty room running over the end of the page being written on,
    /// when there's another page after it: that would push the next page's blocks down.
    /// </summary>
    private double RoomFor(InkBlockView view)
    {
        if (_gaps is not { } gaps || _strokePage < 0 || _strokePage >= gaps.LastPage) return double.PositiveInfinity;
        var r = BoundsInColumn(view);
        if (r.Bottom > gaps.Page(_strokePage).End + 1) return double.PositiveInfinity; // it already goes on over the page
        return gaps.WritableEnd(_strokePage) - r.Top - 12;
    }

    /// <summary>Puts a finished stroke (column coordinates) into the right drawing area, creating one if needed.</summary>
    private void CommitStroke(Stroke stroke)
    {
        if (_page is null) return;

        // Page view: on the empty paper at the end of a page there's no text to write over, so a drawing area goes there.
        var page = _gaps is not null && _strokePage < _gaps.LastPage ? _strokePage : -1;
        var onEmptyPaper = page >= 0 && stroke.Points[0].Y > _gaps!.Page(page).End;
        if (Tools.WriteOverText && !onEmptyPaper)
        {
            var anns = _page.Annotations;
            ReconcileInk(force: true); // so the stroke is tied against the blocks as they are now
            // Areas whose writing was all erased are gone: let go of their stretched edges before writing again,
            // so an old area doesn't come back around the new writing.
            var stale = CurrentSlots() is { } nowSlots
                ? TextInkAnchors.StaleJoins(_inkAnchors.Groups(anns, nowSlots, JoinFlags()), JoinFlags()).Select(i => _views[i].Block).ToList()
                : new List<Block>();
            foreach (var b in stale) b.JoinNext = false;
            anns.Add(stroke);
            _inkAnchors.Relocate(new[] { stroke });
            Undo.Push(() => { anns.Remove(stroke); foreach (var b in stale) b.JoinNext = true; _overlay.Invalidate(); MarkDirty(); },
                      () => { foreach (var b in stale) b.JoinNext = false; anns.Add(stroke); _overlay.Invalidate(); MarkDirty(); });
            MarkDirty();
            return;
        }

        var start = stroke.Points[0];
        var bounds = InkGeometry.Bounds(stroke);
        InkBlockView? target = null;
        float originX = 0, originY = 0;

        // 1) Started inside a drawing area, or close enough above or below one: join it (and merge any second
        //    area the stroke reaches), instead of opening a new area.
        var slots = SlotsForJoin();
        if (InkJoin.Plan(slots, start.Y, bounds.Y, bounds.Bottom) is { } plan)
        {
            // Ink above the area's top also goes this way, so the area makes room for it.
            if (plan.Restructures || bounds.Y < slots[plan.First].Top)
            {
                JoinAndMerge(stroke, plan, slots);
                return;
            }
            target = (InkBlockView)_views[plan.First];
            var r = BoundsInColumn(target);
            originX = (float)r.Left;
            originY = (float)r.Top;
        }

        if (target is null)
        {
            // 2) Otherwise open a new drawing area after the block the pen touched.
            int insertAt = 0;
            double newTop = BoundsInColumn(_blocksPanel).Top;
            var places = BlockBounds();
            for (int i = 0; i < _views.Count; i++)
            {
                var r = places[i];
                if (page >= 0 && r.Top >= _gaps!.Page(page).End - 0.5) break; // on the next page
                if (r.Top <= start.Y)
                {
                    insertAt = i + 1;
                    newTop = r.Bottom + 4;
                }
            }
            var block = new Block { Type = BlockType.Ink };
            float shift = 0;
            if (bounds.Y < newTop + 8) shift = (float)(newTop + 12 - bounds.Y); // started on text: nudge it into the new area
            block.Height = Math.Max(220, bounds.Bottom + shift - newTop + 160);
            // With more pages after this one, only as much room as this page has left.
            if (page >= 0) block.Height = Math.Min(block.Height, Math.Max(bounds.Bottom + shift - newTop + 8, _gaps!.WritableEnd(page) - newTop - 12));
            target = (InkBlockView)InsertBlockAt(insertAt, block);
            originX = 0;
            originY = (float)newTop - shift;
            var created = block;
            InkGeometry.Translate(stroke, -originX, -originY);
            created.Strokes.Add(stroke);
            target.Redraw();
            Undo.Push(() => { var v = ViewFor(created); if (v is not null) RemoveBlock(v); },
                      () => InsertBlockAt(Math.Min(insertAt, _views.Count), created));
            QueueRecognition(created);
            MarkDirty();
            return;
        }

        InkGeometry.Translate(stroke, -originX, -originY);
        var owner = target.Block.Strokes;
        var view = target;
        owner.Add(stroke);
        view.GrowToFit(most: RoomFor(view));
        view.Redraw();
        Undo.Push(() => { owner.Remove(stroke); view.Redraw(); MarkDirty(); },
                  () => { owner.Add(stroke); view.Redraw(); MarkDirty(); });
        QueueRecognition(target.Block);
        MarkDirty();
    }

    /// <summary>The page's blocks as the join planner sees them (column coordinates).</summary>
    private List<BlockSlot> SlotsForJoin()
    {
        var slots = new List<BlockSlot>(_views.Count);
        var places = BlockBounds();
        for (var i = 0; i < _views.Count; i++)
        {
            var v = _views[i];
            var r = places[i];
            // Page view: ink never joins an area on another sheet of paper, however close that is in the flow.
            if (_gaps is { } gaps && _strokePage >= 0 && _strokePage < gaps.Count)
            {
                var (pageTop, pageEnd) = gaps.Page(_strokePage);
                if (_strokePage < gaps.LastPage && r.Top >= pageEnd - 0.5) r.Y += 1e5;
                else if (_strokePage > 0 && r.Bottom <= pageTop + 0.5) r.Y -= 1e5;
            }
            var kind = v is InkBlockView ? SlotKind.Ink
                : v.Block.Type == BlockType.Paragraph && v.Block.Text.Trim().Length == 0 ? SlotKind.EmptyText
                : SlotKind.Other;
            slots.Add(new BlockSlot((float)r.Top, (float)r.Bottom, kind, v is InkBlockView { Block.ImagePath: not null }));
        }
        return slots;
    }

    /// <summary>
    /// Ink written near drawing areas: the areas from plan.First to plan.Last become one, the empty paragraphs
    /// between them (and between the ink and the area) move below it, and every stroke keeps its place on screen.
    /// </summary>
    private void JoinAndMerge(Stroke stroke, JoinPlan plan, List<BlockSlot> slots)
    {
        ClearSelection();
        var before = _views.Skip(plan.Lead).Take(plan.Last - plan.Lead + 1).Select(v => v.Block).ToList();
        var target = _views[plan.First].Block;
        var left = (float)BoundsInColumn(_views[plan.First].Element).Left;
        var areas = new List<(Block Block, float Top)>();
        for (int i = plan.First; i <= plan.Last; i++)
            if (_views[i] is InkBlockView) areas.Add((_views[i].Block, slots[i].Top));
        var after = new List<Block> { target };
        after.AddRange(before.Where(b => b.Type != BlockType.Ink));
        var snapBefore = SnapshotInk(areas.Select(a => a.Block));

        ReplaceBlocks(plan.Lead, before, after);
        _blocksPanel.UpdateLayout();
        if (ViewFor(target) is not InkBlockView view) return;
        var top = (float)BoundsInColumn(view).Top;

        var strokes = new List<Stroke>();
        double height = 0;
        foreach (var (block, oldTop) in areas)
        {
            var dy = oldTop - top;
            foreach (var st in block.Strokes) { InkGeometry.Translate(st, 0, dy); strokes.Add(st); }
            height = Math.Max(height, dy + block.Height);
        }
        InkGeometry.Translate(stroke, -left, -top);
        strokes.Add(stroke);
        var above = InkGeometry.Bounds(stroke).Y;
        if (above < 0)
        {
            // The ink starts above where the area can reach: make room at the top.
            var shift = 8 - above;
            foreach (var st in strokes) InkGeometry.Translate(st, 0, shift);
            height += shift;
        }
        target.Strokes = strokes;
        view.SetHeight(height);
        view.GrowToFit(most: RoomFor(view));
        view.Redraw();
        var snapAfter = SnapshotInk(new[] { target });

        var lead = plan.Lead;
        Undo.Push(() => { ClearSelection(); RestoreInk(snapBefore); ReplaceBlocks(lead, after, before); },
                  () => { ClearSelection(); RestoreInk(snapAfter); ReplaceBlocks(lead, before, after); });
        QueueRecognition(target);
        MarkDirty();
    }

    private static List<(Block Block, List<Stroke> Strokes, double Height)> SnapshotInk(IEnumerable<Block> blocks) =>
        blocks.Select(b => (b, b.Strokes.Select(s => s.Clone()).ToList(), b.Height)).ToList();

    private static void RestoreInk(List<(Block Block, List<Stroke> Strokes, double Height)> snap)
    {
        foreach (var (b, strokes, h) in snap)
        {
            b.Strokes = strokes.Select(s => s.Clone()).ToList();
            b.Height = h;
        }
    }

    /// <summary>
    /// Swaps <paramref name="from"/> for <paramref name="to"/> (fresh views), wherever those blocks are now. Typing isn't
    /// in this undo history, so by the time of an undo, lines added or removed above can have moved them: going by
    /// position replaced the wrong blocks. Text deleted since stays deleted. <paramref name="at"/> is where the blocks
    /// go if none of <paramref name="from"/> is left.
    /// </summary>
    private void ReplaceBlocks(int at, List<Block> from, List<Block> to)
    {
        var old = from.Select(ViewFor).OfType<IBlockView>().ToList();
        if (old.Count > 0) at = old.Min(IndexOf);
        at = Math.Clamp(at, 0, _views.Count);
        foreach (var b in to.Where(b => b.Type == BlockType.Ink || old.Any(v => v.Block == b)).ToList()) InsertBlockAt(at++, b);
        foreach (var v in old) RemoveBlock(v);
    }

    private IEnumerable<(List<Stroke> Owner, InkBlockView? View, float Ox, float Oy)> InkOwners()
    {
        if (_page is null) yield break;
        var places = _gaps is null ? null : BlockBounds();
        for (var i = 0; i < _views.Count; i++)
        {
            if (_views[i] is not InkBlockView v) continue;
            var r = places?[i] ?? BoundsOnScreen(v);
            yield return (v.Block.Strokes, v, (float)r.Left, (float)r.Top);
        }
        yield return (_page.Annotations, null, 0, 0);
    }

    private void EraseAt(StrokePoint p)
    {
        var radius = Tools.EraserWidth;
        foreach (var (owner, view, ox, oy) in InkOwners())
        {
            for (int i = owner.Count - 1; i >= 0; i--)
            {
                if (!InkGeometry.HitTest(owner[i], p.X - ox, p.Y - oy, radius)) continue;
                _erased.Add((owner, owner[i], i, view));
                owner.RemoveAt(i);
                if (view is not null) view.Redraw();
                else _overlay.Invalidate();
            }
        }
    }

    private void RedrawAll(IEnumerable<InkBlockView?> views)
    {
        foreach (var v in views.Distinct()) v?.Redraw();
        _overlay.Invalidate();
        MarkDirty();
    }

    // =====================================================================================  selection

    private void SelectInLasso(List<StrokePoint> lasso)
    {
        ClearSelection();
        if (lasso.Count < 3) return;
        foreach (var (owner, view, ox, oy) in InkOwners())
        {
            var local = lasso.Select(p => new StrokePoint(p.X - ox, p.Y - oy)).ToList();
            foreach (var s in owner)
            {
                if (!InkGeometry.IsInLasso(s, local)) continue;
                _selection.Add((owner, s, view));
                view?.Selected.Add(s);
            }
        }
        foreach (var v in _selection.Select(x => x.View).OfType<InkBlockView>().Distinct()) v.Redraw();
    }

    private (List<Stroke> Owner, Stroke Stroke, InkBlockView? View)? HitStroke(StrokePoint p, float radius)
    {
        foreach (var (owner, view, ox, oy) in InkOwners())
            for (int i = owner.Count - 1; i >= 0; i--)
                if (InkGeometry.HitTest(owner[i], p.X - ox, p.Y - oy, radius)) return (owner, owner[i], view);
        return null;
    }

    /// <summary>Selects a touched stroke plus the strokes crossing it (so a tap picks up a whole letter or word piece).</summary>
    private void SelectAround((List<Stroke> Owner, Stroke Stroke, InkBlockView? View) hit)
    {
        ClearSelection();
        var b = InkGeometry.Bounds(hit.Stroke).Inflate(4);
        foreach (var s in hit.Owner)
        {
            // Shapes, lines and highlights are objects of their own. Handwriting picks up the crossing strokes of
            // the same pen (the dot of an i, the cross of a t), never a shape or a highlight it touches.
            bool overlaps;
            if (s == hit.Stroke) overlaps = true;
            else if (!InkGeometry.IsHandwriting(hit.Stroke) || !InkGeometry.IsHandwriting(s) || s.Tool != hit.Stroke.Tool) overlaps = false;
            else
            {
                var o = InkGeometry.Bounds(s);
                overlaps = o.X <= b.Right && o.Right >= b.X && o.Y <= b.Bottom && o.Bottom >= b.Y;
            }
            if (!overlaps) continue;
            _selection.Add((hit.Owner, s, hit.View));
            hit.View?.Selected.Add(s);
        }
        hit.View?.Redraw();
        _overlay.Invalidate();
    }

    /// <summary>Selects every stroke in one drawing area (and shows the selection menu).</summary>
    private void SelectAllIn(InkBlockView view)
    {
        ClearSelection();
        foreach (var s in view.Block.Strokes)
        {
            _selection.Add((view.Block.Strokes, s, view));
            view.Selected.Add(s);
        }
        view.Redraw();
        _overlay.Invalidate();
        if (_selection.Count == 0) return;
        ShowSelectionMenu();
    }

    public void SelectAllInk()
    {
        ClearSelection();
        foreach (var (owner, view, _, _) in InkOwners())
            foreach (var s in owner)
            {
                _selection.Add((owner, s, view));
                view?.Selected.Add(s);
            }
        foreach (var v in _views.OfType<InkBlockView>()) v.Redraw();
        _overlay.Invalidate();
    }

    public void ClearSelection()
    {
        _freshShape = false;
        _selAngle = 0;
        if (_selection.Count == 0) return;
        foreach (var v in _selection.Select(x => x.View).OfType<InkBlockView>().Distinct())
        {
            v.Selected.Clear();
            v.Redraw();
        }
        _selection.Clear();
        _overlay.Invalidate();
    }

    private RectF SelectionBounds()
    {
        RectF r = default;
        var offsets = InkOwners().ToDictionary(o => (object)o.Owner, o => (o.Ox, o.Oy));
        foreach (var (owner, s, _) in _selection)
        {
            var b = InkGeometry.Bounds(s);
            var (ox, oy) = offsets.TryGetValue(owner, out var o) ? o : (0f, 0f);
            r = r.Union(new RectF(b.X + ox, b.Y + oy, b.Width, b.Height));
        }
        return r;
    }

    private static readonly uint[] ExtraSelectionColors = { 0xFF1E9E4A, 0xFFF08C1E, 0xFF9C27B0, 0xFF5F6368 };

    /// <summary>
    /// The menu on selected ink: convert, copy, cut, delete and colour. (Drag the eight handles around the
    /// selection to resize it, or drag inside it to move it.)
    /// </summary>
    private void ShowSelectionMenu()
    {
        var flyout = new Flyout();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        void Action(string icon, string text, Action a)
        {
            var b = new Button
            {
                Content = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new Icon(icon, 18) { HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = text, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
                MinWidth = 62, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            b.Click += (_, _) => { flyout.Hide(); a(); };
            actions.Children.Add(b);
        }
        Action(IconPaths.Type, "To text", () => _ = ConvertSelectionToTextAsync());
        Action(IconPaths.Copy, "Copy", CopySelection);
        Action(IconPaths.Scissors, "Cut", () => { CopySelection(); DeleteSelection(); });
        Action(IconPaths.Trash, "Delete", DeleteSelection);

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 8, 6, 2) };
        foreach (var c in Tools.PenPresets.Concat(ExtraSelectionColors).Distinct())
        {
            var color = c;
            var sw = new Button
            {
                Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(InkRenderer.ToColor(InkRenderer.DisplayColor(color) | 0xFF000000)),
                BorderBrush = InkToolbar.Res("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
            };
            ToolTipService.SetToolTip(sw, "Recolour the selection");
            sw.Click += (_, _) => { RecolorSelection(color); flyout.Hide(); };
            colors.Children.Add(sw);
        }

        var picker = new ColorPicker
        {
            IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false, IsHexInputVisible = true,
            Visibility = Visibility.Collapsed,
        };
        var apply = new Button
        {
            Content = "Apply colour", HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        apply.Click += (_, _) =>
        {
            var col = picker.Color;
            RecolorSelection(InkColors.Join(255, col.R, col.G, col.B));
            flyout.Hide();
        };
        var more = new Button
        {
            Width = 28, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Content = new Icon(IconPaths.Palette, 16), BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        ToolTipService.SetToolTip(more, "Another colour");
        more.Click += (_, _) => { picker.Visibility = Visibility.Visible; apply.Visibility = Visibility.Visible; };
        colors.Children.Add(more);

        var content = new StackPanel { Children = { actions, colors, picker, apply }, Spacing = 4 };
        flyout.Content = content;

        // The menu is light-dismiss, and its overlay used to swallow the next press: touching a handle (or the
        // inside of the frame) only closed the menu, so the handles seemed dead while the menu was up. Let page
        // input pass through the overlay, so the same press closes the menu and grabs the handle.
        flyout.OverlayInputPassThroughElement = this;

        // Keep the menu off the selection frame and every handle's grab zone (it used to open on the
        // bottom-right handle, or wherever the lasso ended).
        var outline = SelectionCorners().ToList();
        if (RotateHandlePoint() is { } rh) outline.Add(rh);
        var tl = ColumnToInputLayer(outline.Min(c => c.X), outline.Min(c => c.Y));
        var br = ColumnToInputLayer(outline.Max(c => c.X), outline.Max(c => c.Y));
        var clear = SelectionMenuClearance;
        var keepOut = new RectF((float)tl.X - clear, (float)tl.Y - clear,
            (float)(br.X - tl.X) + 2 * clear, (float)(br.Y - tl.Y) + 2 * clear);
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var menuW = (float)content.DesiredSize.Width + FlyoutChrome;
        var menuH = (float)content.DesiredSize.Height + FlyoutChrome;
        var (mx, my) = InkGeometry.PlaceMenuOutside(keepOut, menuW, menuH,
            (float)_inputLayer.ActualWidth, (float)_inputLayer.ActualHeight);
        flyout.ShowAt(_inputLayer, new FlyoutShowOptions
        {
            Position = new Point(mx, my),
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
            ExclusionRect = new Rect(keepOut.X, keepOut.Y, Math.Max(0, keepOut.Width), Math.Max(0, keepOut.Height)),
            ShowMode = FlyoutShowMode.Standard,
        });
    }

    /// <summary>Screen pixels kept clear around the selection frame: a handle's radius plus the pen's grab zone.</summary>
    private const float SelectionMenuClearance = 34;
    /// <summary>The flyout presenter's padding and border around its content.</summary>
    private const float FlyoutChrome = 36;

    private void RecolorSelection(uint color)
    {
        var items = _selection.Select(x => (x.Stroke, Old: x.Stroke.Color, x.View)).ToList();
        foreach (var x in items) x.Stroke.Color = x.Stroke.Tool == StrokeTool.Highlighter ? x.Old : color;
        RedrawAll(items.Select(x => x.View));
        Undo.Push(() => { foreach (var x in items) x.Stroke.Color = x.Old; RedrawAll(items.Select(i => i.View)); },
                  () => { foreach (var x in items) x.Stroke.Color = x.Stroke.Tool == StrokeTool.Highlighter ? x.Old : color; RedrawAll(items.Select(i => i.View)); });
    }

    public void CopySelection()
    {
        if (_selection.Count == 0) return;
        var offsets = InkOwners().ToDictionary(o => (object)o.Owner, o => (o.Ox, o.Oy));
        var copies = new List<Stroke>();
        foreach (var (owner, s, _) in _selection)
        {
            var c = s.Clone();
            var (ox, oy) = offsets.TryGetValue(owner, out var o) ? o : (0f, 0f);
            InkGeometry.Translate(c, ox, oy); // store in column coordinates
            copies.Add(c);
        }
        var b = InkGeometry.Bounds(copies);
        foreach (var c in copies) InkGeometry.Translate(c, -b.X, -b.Y); // normalise to top-left
        _inkClipboard = copies;
        var pkg = new DataPackage();
        pkg.SetText(""); // clears other clipboard content so Paste knows ink is newest
        Clipboard.SetContent(pkg);
    }

    public void DeleteSelection()
    {
        if (_selection.Count == 0) return;
        var removed = _selection.Select(x => (x.Owner, x.Stroke, Index: x.Owner.IndexOf(x.Stroke), x.View)).OrderBy(x => x.Index).ToList();
        ClearSelection();
        foreach (var x in removed) x.Owner.Remove(x.Stroke);
        RedrawAll(removed.Select(x => x.View));
        Undo.Push(() => { foreach (var x in removed) x.Owner.Insert(Math.Min(x.Index, x.Owner.Count), x.Stroke); RedrawAll(removed.Select(r => r.View)); },
                  () => { foreach (var x in removed) x.Owner.Remove(x.Stroke); RedrawAll(removed.Select(r => r.View)); });
    }

    public Task ConvertSelectionToTextAsync()
    {
        if (_selection.Count == 0)
        {
            Message?.Invoke("Lasso some handwriting first (lasso tool, or hold the pen button), then choose Convert to text.", InfoBarSeverity.Informational);
            return Task.CompletedTask;
        }
        var items = _selection.ToList();
        ClearSelection();
        return ConvertStrokesAsync(items);
    }

    /// <summary>Recognises the strokes, removes them and inserts the text as a paragraph after their drawing area.</summary>
    private async Task ConvertStrokesAsync(List<(List<Stroke> Owner, Stroke Stroke, InkBlockView? View)> items)
    {
        if (items.Count == 0 || _page is null) return;
        var text = await Handwriting.RecognizeAsync(items.Select(i => i.Stroke).OrderBy(s => InkGeometry.Bounds(s).Y).ToList());
        if (string.IsNullOrWhiteSpace(text))
        {
            Message?.Invoke("Couldn't read that handwriting. Check that a handwriting language is installed in Windows Settings > Time & language > Language.", InfoBarSeverity.Warning);
            return;
        }

        var ownerView = items.Select(i => i.View).FirstOrDefault(v => v is not null);
        var removed = items.Select(x => (x.Owner, x.Stroke, Index: x.Owner.IndexOf(x.Stroke), x.View)).OrderBy(x => x.Index).ToList();
        foreach (var x in removed) x.Owner.Remove(x.Stroke);
        RedrawAll(removed.Select(x => x.View));

        var paragraph = new Block { Type = BlockType.Paragraph, Text = text };
        int at = ownerView is not null ? IndexOf(ownerView) + 1 : _views.Count;
        InsertBlockAt(at, paragraph);

        // Remove the drawing area if conversion emptied it.
        Block? removedInk = null;
        int inkIndex = -1;
        if (ownerView is not null && ownerView.Block.Strokes.Count == 0 && ownerView.Block.ImagePath is null)
        {
            removedInk = ownerView.Block;
            inkIndex = IndexOf(ownerView);
            RemoveBlock(ownerView);
        }

        Undo.Push(
            () =>
            {
                if (ViewFor(paragraph) is { } pv) RemoveBlock(pv);
                if (removedInk is not null) InsertBlockAt(Math.Min(inkIndex, _views.Count), removedInk);
                foreach (var x in removed) x.Owner.Insert(Math.Min(x.Index, x.Owner.Count), x.Stroke);
                RedrawAll(_views.OfType<InkBlockView>());
            },
            () =>
            {
                foreach (var x in removed) x.Owner.Remove(x.Stroke);
                var pos = removedInk is not null && ViewFor(removedInk) is { } iv ? IndexOf(iv) + 1 : Math.Min(at, _views.Count);
                InsertBlockAt(pos, paragraph);
                if (removedInk is not null && ViewFor(removedInk) is { } iv2) RemoveBlock(iv2);
                RedrawAll(_views.OfType<InkBlockView>());
            });
        MarkDirty();
    }

    // =====================================================================================  paste

    public async Task PasteAsync()
    {
        if (_page is null) return;
        try
        {
            var content = Clipboard.GetContent();
            if (content.Contains(StandardDataFormats.Bitmap))
            {
                var reference = await content.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var decoder = await BitmapDecoder.CreateAsync(stream);
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                using var output = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync();
                var bytes = new byte[output.Size];
                output.Seek(0);
                using (var reader = new DataReader(output))
                {
                    await reader.LoadAsync((uint)output.Size);
                    reader.ReadBytes(bytes);
                }
                var rel = App.Library.SaveAttachment(bytes, ".png");
                var at = _focused is null ? _views.Count : IndexOf(_focused) + 1;
                InsertBlockAt(at, new Block { Type = BlockType.Image, ImagePath = rel, ImageWidth = bitmap.PixelWidth, ImageHeight = bitmap.PixelHeight });
                return;
            }
            if (_inkClipboard is { Count: > 0 } && (!content.Contains(StandardDataFormats.Text) || string.IsNullOrEmpty(await content.GetTextAsync())))
            {
                var target = _focused as InkBlockView ?? _views.OfType<InkBlockView>().LastOrDefault() ?? InsertInkBlock();
                var copies = _inkClipboard.Select(s => s.Clone()).ToList();
                var y = (float)Math.Max(10, InkGeometry.MaxY(target.Block.Strokes) + 16);
                foreach (var c in copies) InkGeometry.Translate(c, 40, y);
                var owner = target.Block.Strokes;
                owner.AddRange(copies);
                target.GrowToFit();
                target.Redraw();
                Undo.Push(() => { foreach (var c in copies) owner.Remove(c); target.Redraw(); MarkDirty(); },
                          () => { owner.AddRange(copies); target.Redraw(); MarkDirty(); });
                MarkDirty();
                return;
            }
            if (content.Contains(StandardDataFormats.Text))
            {
                var text = await content.GetTextAsync();
                if (string.IsNullOrEmpty(text)) return;
                var at = _focused is null ? _views.Count : IndexOf(_focused) + 1;
                foreach (var para in text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
                    InsertBlockAt(at++, new Block { Type = BlockType.Paragraph, Text = para.Trim('\n') });
            }
        }
        catch (Exception ex)
        {
            App.Log("Paste failed: " + ex);
            Message?.Invoke("Couldn't paste that: " + ex.Message, InfoBarSeverity.Warning);
        }
    }

    // =====================================================================================  handwriting search index

    private void QueueRecognition(Block block)
    {
        _recognizeQueue.Add(block);
        _recognizeTimer.Stop();
        _recognizeTimer.Start();
    }

    private bool _recognizing;

    private async Task RecognizeQueuedAsync()
    {
        if (_recognizing) { _recognizeTimer.Start(); return; } // the last reading isn't done: wait for the next pause
        _recognizing = true;
        try
        {
            var blocks = _recognizeQueue.ToList();
            _recognizeQueue.Clear();
            foreach (var b in blocks)
            {
                if (!IsOnPage(b)) continue;
                var text = await Handwriting.RecognizeAsync(b);
                if (text == b.Text || !IsOnPage(b)) continue; // another page may have been opened meanwhile
                b.Text = text; // ink blocks keep recognised text only for search
                MarkDirty();
            }
        }
        finally { _recognizing = false; }

        bool IsOnPage(Block b) => _page is not null && (_page.Blocks.Contains(b) || ViewFor(b) is not null);
    }

    // =====================================================================================  overlay drawing

    private void OnOverlayRegions(CanvasVirtualControl sender, CanvasRegionsInvalidatedEventArgs args)
    {
        SyncTouchTargets();
        SyncAreaGrips();
        foreach (var region in args.InvalidatedRegions)
        {
            using var ds = sender.CreateDrawingSession(region);
            ds.Clear(Microsoft.UI.Colors.Transparent);
            DrawOverlay(ds, region);
        }
    }

    /// <param name="region">The overlay area being redrawn (overlay coordinates). Strokes outside it are skipped.</param>
    private void DrawOverlay(Microsoft.Graphics.Canvas.CanvasDrawingSession ds, Rect region)
    {
        if (_page is null) return;
        Point o;
        try { o = _column.TransformToVisual(_overlay).TransformPoint(new Point(0, 0)); }
        catch { return; }
        // Column coordinates -> overlay coordinates (both are inside the zoomed content, so no zoom factor here).
        ds.Transform = Matrix3x2.CreateTranslation((float)o.X, (float)o.Y);
        var offset = Vector2.Zero;
        // The redrawn region in column coordinates. While the pen writes only a small box around the newest segment is
        // redrawn, so skipping strokes outside it keeps each frame cheap however much ink the page holds.
        var clip = new RectF((float)(region.X - o.X), (float)(region.Y - o.Y), (float)region.Width, (float)region.Height);
        var selected = _selection.Count > 0 ? _selection.Select(x => x.Stroke).ToHashSet() : null;

        if (_gaps is { Count: > 1 } gaps)
        {
            // Page view: each sheet's part of the ink, moved down to that sheet and cut at its edges.
            var column = ds.Transform;
            for (var i = 0; i < gaps.Count; i++)
            {
                var (from, to) = gaps.Page(i);
                var shift = (float)gaps.Shift(i);
                // Above the first page's blocks is the title, and below the last one's the rest of the paper.
                var top = i == 0 ? clip.Y : Math.Max(clip.Y, (float)from + shift);
                var bottom = i == gaps.LastPage ? clip.Bottom : Math.Min(clip.Bottom, (float)to + shift);
                if (bottom <= top) continue;
                using (ds.CreateLayer(1f, new Rect(clip.X, top, clip.Width, bottom - top)))
                {
                    ds.Transform = Matrix3x2.CreateTranslation(0, shift) * column;
                    DrawOverText(ds, new RectF(clip.X, top - shift, clip.Width, bottom - top), selected);
                }
                ds.Transform = column;
            }
        }
        else DrawOverText(ds, clip, selected);

        if (_live.Count > 0)
        {
            if (_gesture == Gesture.Lasso)
            {
                InkRenderer.DrawLasso(ds, _gaps is null ? _live : _live.Select(p => p with { Y = (float)ToScreen(p.Y) }).ToList(), offset);
            }
            else if (_liveStroke is not null)
            {
                var tmp = _liveStroke.Clone();
                tmp.Points = _live; // drawn right away and not kept, so no copy of the points is needed
                var shift = _strokePage >= 0 ? (float)_strokeShift : 0;
                InkRenderer.DrawStroke(ds, tmp, new Vector2(0, shift), adaptive: _liveAdaptive, clip: clip with { Y = clip.Y - shift });
            }
        }

        if (_selection.Count > 0)
        {
            (float X, float Y) Shown((float X, float Y) p) => (p.X, (float)ToScreen(p.Y));
            var handles = SelectionHandlePoints().Select(Shown).ToArray();
            if (IsLineSelection) InkRenderer.DrawHandles(ds, handles, offset);
            else
            {
                InkRenderer.DrawSelection(ds, SelectionCorners().Select(Shown).ToArray(), handles, offset, frame: !_freshShape);
                if (RotateHandlePoint() is { } rot)
                {
                    var f = SelectionFrameLocal();
                    InkRenderer.DrawRotateHandle(ds, Shown(InkGeometry.Rotate(f.X + f.Width / 2, f.Y, _selAngle)), Shown(rot), offset);
                }
            }
        }
    }

    /// <summary>The outline of a writing area and the ink written over text, in flow coordinates.</summary>
    private void DrawOverText(Microsoft.Graphics.Canvas.CanvasDrawingSession ds, RectF clip, HashSet<Stroke>? selected)
    {
        var offset = Vector2.Zero;
        DrawInkBorder(ds);
        foreach (var s in _page!.Annotations)
        {
            if (!InkGeometry.Bounds(s).Inflate(4).Intersects(clip)) continue; // Bounds pads by the widest pressure width; 4 covers the halo
            if (selected?.Contains(s) == true)
            {
                var halo = s.Clone();
                halo.Color = 0x551F5FE0; halo.Width += 6; halo.Uniform = true; halo.Fill = 0; halo.Tool = StrokeTool.Pen;
                InkRenderer.DrawStroke(ds, halo, offset, adaptive: false);
            }
            InkRenderer.DrawStroke(ds, s, offset);
        }
    }

    // =====================================================================================  page dividers

    private void ClearPageDividers()
    {
        _pageBreaks = null;
        _dividerYs = null;
        _dividers.Clear();
        _dividerLayer.Children.Clear();
        if (_gaps is not null) SetGaps(null, new Dictionary<Block, double>(), new Dictionary<IBlockView, List<(double, double)>>());
    }

    /// <summary>
    /// Works out where a PDF export would start new pages and moves the dividers there. The layout is the export's own
    /// (<see cref="PdfExporter.PageBreaks"/>), because text wraps differently in a PDF than on screen, and runs in the
    /// background on a copy of the page.
    /// </summary>
    private void UpdatePageDividers()
    {
        _dividerTimer.Stop();
        if (!_dividersShown || _page is null)
        {
            ClearPageDividers();
            PageInfoChanged?.Invoke();
            return;
        }
        if (_dividersRunning) { _dividersStale = true; return; }
        _dividersRunning = true;
        var page = _page;
        var views = _views.ToList();
        // Only what the layout needs. An area's height already covers its strokes; page view also needs to know how far
        // down each one goes, to cut the area between them.
        var paged = _paged;
        static Stroke Extent(Stroke s) => new() { Width = s.Width, Points = { s.Points.MinBy(p => p.Y), s.Points.MaxBy(p => p.Y) } };
        var copy = new Page
        {
            Paged = paged, Id = page.Id, SectionId = page.SectionId, Title = page.Title, UpdatedAt = page.UpdatedAt,
            Blocks = views.Select(v => v.Block).Select(b => new Block
            {
                Type = b.Type, Text = b.Text, Checked = b.Checked, Indent = b.Indent, LineSpacing = b.LineSpacing,
                Strokes = paged && b.Type == BlockType.Ink ? b.Strokes.Where(s => s.Points.Count > 0).Select(Extent).ToList() : new(),
                Height = b.Type == BlockType.Ink ? PageLayout.InkHeight(b) : b.Height,
                ImagePath = b.ImagePath, ImageWidth = b.ImageWidth, ImageHeight = b.ImageHeight,
                PdfPath = b.PdfPath, PdfPage = b.PdfPage, PdfBlank = b.PdfBlank, DisplayWidth = b.DisplayWidth,
            }).ToList(),
        };
        _ = Task.Run(() =>
        {
            IReadOnlyList<PdfBreak>? breaks = null;
            try { breaks = new PdfExporter(App.Library).PageBreaks(copy); }
            catch (Exception ex) { App.Log("Page dividers not updated: " + ex.Message); }
            DispatcherQueue.TryEnqueue(() =>
            {
                _dividersRunning = false;
                var stale = _dividersStale;
                _dividersStale = false;
                if (_dividersShown && _page == page && _paged == paged && breaks is not null)
                {
                    _pageBreaks = breaks.Where(b => b.Block >= 0).Select(b => (views[b.Block], b.Char, b.InkY)).ToList();
                    PlacePageDividers();
                }
                if (stale) UpdatePageDividers();
            });
        });
    }

    /// <summary>Places the dividers again once the layout that just changed has settled.</summary>
    private void QueuePlaceDividers()
    {
        if ((_pageBreaks is null && !_paged) || _dividersQueued) return;
        _dividersQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { _dividersQueued = false; PlacePageDividers(); });
    }

    private void PlacePageDividers()
    {
        if (_paged) { PlaceSheets(); return; }
        if (_pageBreaks is null) return;
        var ys = new List<double>(_pageBreaks.Count);
        var top = _blocksPanel.ActualOffset.Y;
        var present = _views.ToHashSet();
        foreach (var (view, index, inkY) in _pageBreaks)
        {
            if (!present.Contains(view)) continue; // just deleted: the next update sorts it out
            var into = view is TextBlockView text ? text.LineGapAt(index) : inkY;
            // Between two blocks, the line goes in the middle of the space between them.
            if (into <= 0) into = -view.Element.Margin.Top / 2;
            ys.Add(top + view.Element.ActualOffset.Y + into);
        }
        ShowDividers(ys);
    }

    /// <summary>Puts a line at each page break, with the number of the page that starts there (page view numbers its sheets instead).</summary>
    private void ShowDividers(List<double> ys)
    {
        _dividerYs = ys;
        while (_dividers.Count > ys.Count)
        {
            _dividerLayer.Children.Remove(_dividers[^1].Line);
            _dividerLayer.Children.Remove(_dividers[^1].Label);
            _dividers.RemoveAt(_dividers.Count - 1);
        }
        while (_dividers.Count < ys.Count)
        {
            var line = new Microsoft.UI.Xaml.Shapes.Line
            {
                StrokeThickness = 1, StrokeDashArray = new DoubleCollection { DividerDash, DividerGap },
                Stroke = Palette.Get("PageDivider"),
            };
            // The page that starts here, just under the line. Solid behind, for narrow windows where it's over the text.
            var label = new Border
            {
                Background = Palette.Get("SolidBackgroundFillColorBaseBrush"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2),
                Child = new TextBlock { Text = $"Page {_dividers.Count + 2}", FontSize = 11, Foreground = Palette.TextSecondary },
            };
            _dividerLayer.Children.Add(line);
            _dividerLayer.Children.Add(label);
            _dividers.Add((line, label));
        }
        for (var i = 0; i < ys.Count; i++)
        {
            var y = ys[i] - _column.Padding.Top;
            Canvas.SetTop(_dividers[i].Line, y);
            Canvas.SetTop(_dividers[i].Label, y + 3);
            _dividers[i].Label.Visibility = _paged ? Visibility.Collapsed : Visibility.Visible;
        }
        _dividerSpan = default;
        FitDividersToWindow();
        PageInfoChanged?.Invoke();
    }

    private const double DividerDash = 6, DividerGap = 5;

    /// <summary>
    /// Stretches the dividers across the window, with the page numbers at its right edge, however the page is zoomed or
    /// scrolled sideways.
    /// </summary>
    private void FitDividersToWindow()
    {
        if (_dividers.Count == 0) return;
        double left, right, labelRight;
        if (_paged)
        {
            // Page view: only in a paragraph longer than a page, and across its sheet.
            left = -PageLayout.SheetMarginX + 1;
            right = PageLayout.ContentWidth + PageLayout.SheetMarginX - 1;
            if (Math.Abs(left - _dividerSpan.Left) < 0.5 && Math.Abs(right - _dividerSpan.Right) < 0.5) return;
            _dividerSpan = (left, right);
            foreach (var (line, _) in _dividers)
            {
                Canvas.SetLeft(line, left);
                line.X2 = right - left;
            }
            return;
        }
        try
        {
            var column = _column.TransformToVisual(_scroll).TransformPoint(new Point(0, 0)).X;
            var clear = Tools.ToolbarDock == ToolbarDock.Right ? 84 : 20; // the toolbar, or the scroll bar
            var zoom = Math.Max(0.01, _scroll.ZoomFactor);
            left = -column / zoom;
            right = (_scroll.ViewportWidth - column) / zoom;
            labelRight = right - clear / zoom;
        }
        catch { return; }
        if (Math.Abs(left - _dividerSpan.Left) < 0.5 && Math.Abs(right - _dividerSpan.Right) < 0.5) return;
        _dividerSpan = (left, right);
        // A bit past both edges, so none shows while scrolling sideways, and starting on a whole dash, so the dashes
        // stay still on the page.
        const double step = DividerDash + DividerGap, spare = 20 * step;
        var start = Math.Floor(left / step) * step - spare;
        foreach (var (line, label) in _dividers)
        {
            Canvas.SetLeft(line, start);
            line.X2 = right + spare - start;
            label.Background = Palette.Get("SolidBackgroundFillColorBaseBrush");
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, labelRight - label.DesiredSize.Width);
        }
    }

    // =====================================================================================  page view

    /// <summary>
    /// Page view: puts each page on its own sheet of paper. Blocks that start a page move down past the gap between two
    /// sheets, and a drawing area that runs over a page's end comes apart there. Every sheet is at least a US Letter page
    /// long. A paragraph longer than a page can't come apart: its sheet is longer, with a dashed line at the break.
    /// </summary>
    private void PlaceSheets()
    {
        if (_page is null || !_paged) return;
        if (_gesture != Gesture.None) { _sheetsWaiting = true; return; } // not under the pen
        var breaks = (_pageBreaks ?? new()).ToLookup(b => b.View);
        var cuts = new List<PageGaps.Cut>();
        var above = new List<(Block Block, int Cut)>();
        var inside = new List<(IBlockView View, double Y, int Cut)>();
        var splits = new List<(IBlockView View, double Into)>();
        var top = HiddenTop;
        double start = top, y = BoundsOnScreen(_blocksPanel).Y;
        foreach (var view in _views)
        {
            var m = view.Element.Margin;
            var h = FlowHeight(view);
            foreach (var (_, index, inkY) in breaks[view])
            {
                if (view is TextBlockView text && text.LineGapAt(index) is > 0 and var into) { splits.Add((view, into)); continue; }
                var into2 = view is InkBlockView ? inkY : 0;
                if (into2 > h - 1) continue; // it got shorter since: the next update sorts it out
                var at = into2 > 0 ? y + m.Top + into2 : y;
                if (at <= start + 1) continue;
                if (into2 > 0) inside.Add((view, into2, cuts.Count));
                else above.Add((view.Block, cuts.Count));
                cuts.Add(new PageGaps.Cut(at, PageGaps.BlankBelow(at - start), CanFill: into2 <= 0));
                start = at;
            }
            if (view.Element.Visibility == Visibility.Visible) y += m.Top + h + m.Bottom;
        }
        var gaps = new PageGaps(cuts, y, top);
        SetGaps(gaps, above.ToDictionary(a => a.Block, a => gaps.GapAt(a.Cut)),
            inside.GroupBy(i => i.View).ToDictionary(g => g.Key, g => g.Select(i => (i.Y, gaps.GapAt(i.Cut))).ToList()));

        // The paper.
        while (_sheets.Children.Count > gaps.Count) _sheets.Children.RemoveAt(_sheets.Children.Count - 1);
        while (_sheets.Children.Count < gaps.Count)
            _sheets.Children.Add(new Border
            {
                Width = PageLayout.SheetWidth, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                Background = Palette.Get("PageSheet"), BorderBrush = Palette.Get("PageSheetStroke"),
                // The page number, small in the bottom margin, as on a printed page.
                Child = new TextBlock
                {
                    Text = $"Page {_sheets.Children.Count + 1}", FontSize = 11, Foreground = Palette.TextSecondary, Opacity = 0.8,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, PageLayout.SheetMarginX - 4, (PageLayout.SheetMarginBottom - 15) / 2),
                },
            });
        var starts = new List<double>();
        for (var i = 0; i < gaps.Count; i++)
        {
            var (from, to) = gaps.Page(i);
            var sheet = (Border)_sheets.Children[i];
            sheet.Height = PageLayout.SheetMarginTop + (to - from) + gaps.Blank(i) + PageLayout.SheetMarginBottom;
            Canvas.SetTop(sheet, PageLayout.SheetGap + from - top + gaps.Shift(i));
            if (i > 0) starts.Add(from + gaps.Shift(i) - PageLayout.SheetMarginTop - PageLayout.SheetGap / 2);
        }
        if (_pageSizeDrag is null && Math.Abs(_bottomSpacer.Height - RestingSpacer) > 0.25) _bottomSpacer.Height = RestingSpacer;

        // The sheets are the pages, so a page starts halfway across the gap above its sheet.
        _pageStarts = starts;
        ShowDividers(splits.Select(s => BoundsOnScreen(s.View.Element).Y + s.Into).ToList());
    }

    /// <summary>Moves the blocks apart (or back together, with null) for page view.</summary>
    private void SetGaps(PageGaps? gaps, IReadOnlyDictionary<Block, double> above, IReadOnlyDictionary<IBlockView, List<(double Y, double Gap)>> inside)
    {
        if (gaps is null || _gaps?.SameAs(gaps) != true) _overlay.Invalidate();
        else gaps = _gaps; // unchanged: what goes by it doesn't need redoing
        _gaps = gaps;
        _blocksPanel.SetGaps(above);
        foreach (var ink in _views.OfType<InkBlockView>()) ink.SetPageCuts(inside.TryGetValue(ink, out var cuts) ? cuts : []);
        _blockPlaces = null;
        if (_blocksPanel.IsLoaded) _blocksPanel.UpdateLayout(); // the pen and the blocks have to agree on where everything is
    }

    /// <summary>Settings key for the layout of notes whose … menu hasn't picked one: "page" or "pageless".</summary>
    public const string PagedSetting = PageLayout.PagedSetting;

    /// <summary>True when notes without their own choice open in page view (Settings → General → Page layout).</summary>
    public static bool DefaultPaged => App.Library.Store.GetSetting(PagedSetting) == "page";

    /// <summary>Changes the default layout, and the open note's if it has none of its own.</summary>
    public void SetDefaultPaged(bool paged)
    {
        App.Library.Store.SetSetting(PagedSetting, paged ? "page" : "pageless");
        ApplyPageLayout();
    }

    /// <summary>
    /// The sidebar's "Switch to paged / pageless (This document only)" for the open note. Saved in its file, so it
    /// travels with the note.
    /// </summary>
    public void SetPagePaged(bool? paged)
    {
        if (_page is not null && _page.Paged != paged)
        {
            _page.Paged = paged;
            MarkDirty();
        }
        ApplyPageLayout();
    }

    /// <summary>
    /// Shows the open note on sheets of paper (page view) or as one continuous canvas (pageless). Only what's around the
    /// blocks changes: the column keeps its width, so text wraps the same and ink stays where it was written.
    /// </summary>
    private void ApplyPageLayout(bool updateDividers = true)
    {
        var paged = _page is not null && (_page.Paged ?? DefaultPaged);
        var changed = paged != _paged;
        _paged = paged;
        _sheets.Visibility = _paged ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Background = _paged ? Palette.Get("PageDesk") : _pagelessBackground;
        PlaceColumn();
        ColourTopRow();
        _dividerSpan = default;
        SyncPageDividers(update: false);
        if (changed)
        {
            // The two layouts break in different places.
            ClearPageDividers();
            _bottomSpacer.Height = RestingSpacer;
            if (updateDividers) UpdatePageDividers();
        }
        FitDividersToWindow();
        QueuePlaceDividers();
    }

    // =====================================================================================  menus

    /// <summary>
    /// The toolbar's … panel. It's a flyout of switches rather than a menu, so flipping a setting doesn't close it.
    /// </summary>
    private Flyout BuildMoreMenu()
    {
        var flyout = new Flyout();
        var panel = new StackPanel { Spacing = 2, Width = 340 };
        var refresh = new List<Action>();

        void Header(string text) => panel.Children.Add(new TextBlock
        {
            Text = text, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"], Foreground = Palette.TextSecondary,
            Margin = new Thickness(4, panel.Children.Count == 0 ? 0 : 10, 4, 2),
        });

        Grid Row(string text, FrameworkElement control)
        {
            var g = new Grid { ColumnSpacing = 12, Padding = new Thickness(4, 2, 0, 2), MinHeight = 36 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            panel.Children.Add(g);
            return g;
        }

        void Toggle(string text, Func<bool> get, Action<bool> set)
        {
            var ts = new ToggleSwitch { IsOn = get(), OnContent = "", OffContent = "", MinWidth = 0, Width = 52 };
            AutomationProperties.SetName(ts, text);
            ts.Toggled += (_, _) => { if (ts.IsOn != get()) set(ts.IsOn); };
            refresh.Add(() => ts.IsOn = get());
            Row(text, ts);
        }

        void Choice(string text, string[] options, Func<int> get, Action<int> set)
        {
            var cb = new ComboBox { ItemsSource = options, SelectedIndex = get(), Width = 150 };
            AutomationProperties.SetName(cb, text);
            cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0 && cb.SelectedIndex != get()) set(cb.SelectedIndex); };
            refresh.Add(() => cb.SelectedIndex = get());
            Row(text, cb);
        }

        Header("Writing");
        Toggle("Write over text", () => Tools.WriteOverText, Tools.SetWriteOverText);
        Toggle("Draw with mouse and touch", () => Tools.DrawWithMouseAndTouch, Tools.SetDrawWithMouseAndTouch);

        Header("Page");
        Toggle("Show page dividers", () => Tools.ShowPageDividers && !_paged, Tools.SetShowPageDividers);
        // Page view has separate sheets instead, so the switch only matters for pageless notes.
        var dividerSwitch = (ToggleSwitch)((Grid)panel.Children[^1]).Children[1];
        refresh.Add(() => dividerSwitch.IsEnabled = !_paged);

        Header("Pen button");
        Choice("Hold while writing", new[] { "Straight line", "Lasso select" },
            () => Tools.PenButton == PenButtonAction.Lasso ? 1 : 0,
            i => Tools.SetPenButton(i == 1 ? PenButtonAction.Lasso : PenButtonAction.StraightLine));

        Header("Drawing areas");
        Choice("Trim margin", new[] { "Small (24 px)", "Medium (48 px)", "Large (96 px)" },
            () => Tools.TrimMargin switch { <= 30 => 0, >= 72 => 2, _ => 1 },
            i => Tools.SetTrimMargin(i switch { 0 => 24f, 2 => 96f, _ => 48f }));

        flyout.Content = new ScrollViewer { Content = panel, MaxHeight = 640, Padding = new Thickness(0, 0, 8, 0) };
        flyout.Opening += (_, _) => { foreach (var r in refresh) r(); };
        return flyout;
    }

    // =====================================================================================  importing into this page

    private int InsertionIndex() => _focused is null ? _views.Count : IndexOf(_focused) + 1;

    /// <summary>Adds the pages of a PDF to this page as drawing areas (you pick which pages first).</summary>
    private async Task ImportPdfIntoPageAsync()
    {
        if (_page is null || App.Window is null) return;
        var files = await new Services.Dialogs(App.Window).PickOpenFilesAsync(false, ".pdf");
        if (files.Count == 0) return;
        try
        {
            var pages = await Services.PdfPagePicker.PickAsync(files[0], XamlRoot);
            if (pages is null || pages.Count == 0) return;
            Message?.Invoke("Importing PDF…", InfoBarSeverity.Informational);
            var blocks = await Services.PdfImporter.RenderPagesAsync(files[0], pages);
            var at = InsertionIndex();
            foreach (var b in blocks) InsertBlockAt(at++, b);
            Message?.Invoke($"Added {blocks.Count} PDF page(s) to this page. Write on them with your pen.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            App.Log("PDF import into page failed: " + ex);
            Message?.Invoke("Couldn't import that PDF: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Picks an image file and inserts it after the current block.</summary>
    private async Task InsertImageFromPickerAsync()
    {
        if (_page is null || App.Window is null) return;
        var files = await new Services.Dialogs(App.Window).PickOpenFilesAsync(false, ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp");
        if (files.Count == 0) return;
        try { await InsertImageFileAsync(files[0]); }
        catch (Exception ex) { Message?.Invoke("Couldn't add that image: " + ex.Message, InfoBarSeverity.Error); }
    }

    /// <summary>Adds the contents of Markdown files to this page.</summary>
    private async Task ImportMarkdownIntoPageAsync()
    {
        if (_page is null || App.Window is null) return;
        var files = await new Services.Dialogs(App.Window).PickOpenFilesAsync(true, ".md", ".markdown", ".txt");
        if (files.Count == 0) return;
        var importer = new Core.Import.MarkdownImporter(App.Library);
        var at = InsertionIndex();
        foreach (var f in files)
        {
            try
            {
                var parsed = importer.Parse(await File.ReadAllTextAsync(f), Path.GetFileNameWithoutExtension(f), Path.GetDirectoryName(f));
                foreach (var b in parsed.Blocks) InsertBlockAt(at++, b);
            }
            catch (Exception ex)
            {
                Message?.Invoke($"Couldn't import {Path.GetFileName(f)}: {ex.Message}", InfoBarSeverity.Error);
            }
        }
    }
}
