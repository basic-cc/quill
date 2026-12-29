using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Quill.App.Controls;
using Quill.App.Editor;
using Quill.App.Home;
using Quill.App.Ink;
using Quill.App.Onboarding;
using Quill.App.Services;
using Quill.Core;
using Quill.Core.Backup;
using Quill.Core.Diagnostics;
using Quill.Core.Export;
using Quill.Core.Import;
using Quill.Core.Model;
using Quill.Core.Navigation;
using Quill.Core.Storage;
using Windows.Foundation;

namespace Quill.App;

public sealed record SearchHit(SearchResult Result)
{
    public override string ToString()
    {
        var title = string.IsNullOrWhiteSpace(Result.PageTitle) ? "Untitled page" : Result.PageTitle;
        var snippet = Result.Snippet.Replace('\n', ' ');
        return $"{title}  ·  {Result.NotebookTitle} › {Result.SectionTitle}" + (snippet.Length > 0 ? $"\n{snippet}" : "");
    }
}

public sealed class MainWindow : Window
{
    public const string WelcomeTitle = "Welcome to Quill";
    private const string LaunchSetting = "launch.open";
    private const string SidebarSetting = "ui.sidebarOpen";
    /// <summary>What shows at the left edge while the sidebar is hidden: "wheel" (the default) or "panel".</summary>
    private const string EdgePickerSetting = "ui.edgePicker";
    private const string ThemeSetting = "app.theme";
    private const string CrashLogSeenSetting = "crashlog.seen";
    private const string TourSeenSetting = "tour.seen";

    private const double SidebarWidth = 310, SidebarGap = 10;
    /// <summary>Width of the strip at the window's left edge where scrolling flips pages while the sidebar is hidden.</summary>
    private const double EdgeStripWidth = 28;
    /// <summary>How wide the strip gets for a mouse or touchpad, as far as the page's empty margin allows.</summary>
    private const double EdgeStripReach = 90;
    /// <summary>Scroll movement per pixel dragged with a finger: 45 pixels flip a page.</summary>
    private const double EdgeDragScale = PageFlip.PageStep / 45.0;
    /// <summary>How much wider the sidebar gets while the mouse is over it.</summary>
    private const double SidebarHint = 14;
    /// <summary>In a window narrower than this the open sidebar covers the page instead of moving it over.</summary>
    private const double SidebarOverlapWidth = 900;

    private enum View { Home, Editor, Explorer, Settings }

    private readonly Grid _root = new();
    private readonly TitleBar _titleBar;
    /// <summary>The floating panel over the left edge: search, Home, the notebook tree and New.</summary>
    private readonly Grid _sidebar;
    /// <summary>Invisible, down the window's left edge while the sidebar is hidden: scrolling or dragging a finger on it flips pages.</summary>
    private readonly Border _edgeStrip;
    /// <summary>Holds the sidebar and the gap left of it, so the mouse at the window's edge counts as over it.</summary>
    private readonly Grid _sidebarHost;
    /// <summary>Runs while the mouse rests at the left edge, then shows the page wheel.</summary>
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _edgeHover = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
    /// <summary>Where the finger last was while dragging along the left edge.</summary>
    private double? _edgeDragY;
    private readonly PageFlip _flip = new();
    private readonly PageWheel _wheel = new();
    /// <summary>Holds the page wheel, and cuts it off at the pen bar when that is docked on the left.</summary>
    private readonly Grid _wheelHost;
    /// <summary>Lightens the sidebar while the mouse is over it.</summary>
    private readonly Border _sidebarGlow;
    private readonly Button _sidebarArrow;
    private readonly Grid _body;
    private readonly StackPanel _bars;
    private bool _sidebarOpen = true;
    /// <summary>The hidden sidebar is out for a moment over the page, because the pointer is at the left edge.</summary>
    private bool _sidebarPeek;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _peekEnd = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly ScrollViewer _treeScroll;
    private readonly NavTree _tree = new();
    private readonly Button _homeButton;
    private readonly AutoSuggestBox _search;
    private readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(12, 8, 12, 0) };
    private readonly InfoBar _updateBar = new() { IsClosable = true, Margin = new Thickness(12, 8, 12, 0), Severity = InfoBarSeverity.Informational, Title = "Update available" };
    private DispatcherQueueTimer? _updateTimer;
    private readonly PageEditor _editor;
    private readonly ExplorerView _explorer;
    private readonly SettingsView _settings = new();
    private readonly HomeView _home;
    private readonly Dialogs _dialogs;
    private readonly DispatcherQueueTimer _backupTimer;
    private readonly DispatcherQueueTimer _infoTimer;
    private long _lastNewClick = long.MinValue / 2;
    private readonly Button _newButton, _newMenuButton;
    private string? _currentSectionId;
    private string? _currentNotebookId;
    private bool _backupRunning;
    private FileSystemWatcher? _watcher;
    private DispatcherQueueTimer? _rescanTimer;
    private DispatcherQueueTimer? _pollTimer;
    private bool _restartOnClose;
    private View _view = View.Editor;
    /// <summary>Where Settings and the explorer go back to: Home or the page editor, whichever was showing last.</summary>
    private View _backView = View.Home;

    public MainWindow()
    {
        Title = "Quill";
        SystemBackdrop = new MicaBackdrop();
        _dialogs = new Dialogs(this);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1500, 980));

        _editor = new PageEditor(new InkToolState(App.Library.Store));
        _editor.TitleChanged += p => _tree.UpdateTitle(p.Id, p.Title);
        _editor.TitleChanged += _ => UpdateTitleBar();
        _editor.PageInfoChanged += UpdateTitleBar;
        _editor.Message += ShowMessage;

        var explorerSearch = BuildSearchBox();
        explorerSearch.Width = 260;
        _explorer = new ExplorerView(App.Library.Store, explorerSearch, BuildExplorerNewButton()) { Visibility = Visibility.Collapsed };
        _explorer.PageOpened += item => { OpenPage(item.Id); ShowView(View.Editor); };
        _explorer.ItemContextRequested += ShowContextMenu;
        _explorer.OpenLocationRequested += OpenLocation;
        _explorer.OpenLibraryFolderRequested += () => OpenPath(App.Library.RootPath);
        _explorer.CloseRequested += () => ShowView(_backView);
        _explorer.FolderChanged += folder =>
        {
            if (folder?.Kind == NavKind.Section) { _currentSectionId = folder.Id; _currentNotebookId = App.Library.Store.GetSection(folder.Id)?.NotebookId; }
            else if (folder?.Kind == NavKind.Notebook) _currentNotebookId = folder.Id;
        };

        _settings.Visibility = Visibility.Collapsed;
        _settings.CloseRequested += () => ShowView(_backView);
        RegisterSettings();

        _home = new HomeView(App.Library.Store) { Visibility = Visibility.Collapsed };
        _home.PageOpened += id => { OpenPage(id); ShowView(View.Editor); };
        _home.Message += ShowMessage;

        // ---------------- title bar: modern caption buttons
        _titleBar = new TitleBar
        {
            Title = "Quill",
            IsPaneToggleButtonVisible = true,
            IsBackButtonVisible = false,
            Height = 48,
        };
        _titleBar.Resources["TitleBarTitleMargin"] = new Thickness(0, 0, 24, 0); // between "Quill" and the page's name (8 by default)
        _titleBar.PaneToggleRequested += (_, _) => ToggleSidebar();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_titleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        // ---------------- sidebar
        _search = BuildSearchBox();
        _edgeStrip = new Border
        {
            Width = EdgeStripWidth, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Colors.Transparent), ManipulationMode = ManipulationModes.None,
        };
        _edgeStrip.PointerWheelChanged += OnEdgeWheel;
        _edgeStrip.PointerPressed += OnEdgePressed;
        _edgeStrip.PointerMoved += OnEdgeDragged;
        _edgeStrip.PointerReleased += (sender, e) => { OnEdgeDragged(sender, e); EndEdgeDrag(); };
        _edgeStrip.PointerCaptureLost += (_, _) => EndEdgeDrag();
        _edgeStrip.PointerExited += (_, _) => _edgeHover.Stop();
        _edgeHover.Interval = TimeSpan.FromMilliseconds(200);
        _edgeHover.IsRepeating = false;
        _edgeHover.Tick += (_, _) => PeekPages();
        _flipRest.Interval = TimeSpan.FromMilliseconds(FlipRestMs);
        _flipRest.IsRepeating = false;
        _flipRest.Tick += (_, _) => OpenFlipTarget();
        _peekEnd.IsRepeating = false;
        _peekEnd.Tick += (_, _) => EndSidebarPeek();
        _wheel.PointerWheelChanged += OnEdgeWheel;
        _wheel.Dragged += ScrollPages;
        _wheel.DragEnded += () => { _flip.Reset(); _wheel.Settle(); };
        _wheel.PageChosen += slice => FlipTo(slice.PageId, slice.Offset);

        _homeButton = BuildHomeButton();

        _tree.ItemInvoked += OnTreeItemInvoked;
        _tree.ItemContextRequested += ShowContextMenu;
        _tree.OpenLocationRequested += OpenLocation;
        _tree.CollapsedChanged += SaveCollapsed;
        _tree.Collapsed.UnionWith((App.Library.Store.GetSetting("ui.collapsed") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));

        // "New page" makes a page; the arrow joined to it offers a notebook, a folder or an import.
        _newButton = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "\uE710", FontSize = 14 }, new TextBlock { Text = "New page" } } },
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(4, 0, 0, 4),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_newButton, "NewButton");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_newButton, "New page");
        _newButton.Click += async (_, _) =>
        {
            // Double-clicking used to be the way to make a page: don't make two.
            var now = Environment.TickCount64;
            var repeat = now - _lastNewClick < 400;
            _lastNewClick = now;
            if (!repeat) await NewPageAsync();
        };

        var newMenu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedRight };
        AddItem(newMenu, "New notebook", "\uE82D", async () => await NewNotebookAsync());
        AddItem(newMenu, "New folder", "\uE8F4", async () => await NewSectionAsync(null));
        newMenu.Items.Add(new MenuFlyoutSeparator());
        AddItem(newMenu, "Import PDF…", "\uEA90", async () => await ImportPdfAsync());
        AddItem(newMenu, "Import Markdown…", "\uE8B5", async () => await ImportMarkdownAsync());
        _newMenuButton = new Button
        {
            Content = new FontIcon { Glyph = "\uE70D", FontSize = 10 },
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            CornerRadius = new CornerRadius(0, 4, 4, 0), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(1, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Stretch, Flyout = newMenu,
        };
        ToolTipService.SetToolTip(_newMenuButton, "New notebook or folder, import");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_newMenuButton, "NewMenuButton");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_newMenuButton, "New notebook or folder, import");

        var settingsButton = new Button { Content = new FontIcon { Glyph = "", FontSize = 14 }, Padding = new Thickness(10, 6, 10, 6) };
        ToolTipService.SetToolTip(settingsButton, "Settings");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(settingsButton, "SettingsButton");
        settingsButton.Click += (_, _) => ShowView(_view == View.Settings ? _backView : View.Settings);

        var commands = new Grid { Margin = new Thickness(12, 8, 12, 12), ColumnSpacing = 6 };
        commands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        commands.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var newGroup = new Grid();
        newGroup.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        newGroup.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        newGroup.Children.Add(_newButton);
        newGroup.Children.Add(_newMenuButton); Grid.SetColumn(_newMenuButton, 1);
        commands.Children.Add(newGroup);
        commands.Children.Add(settingsButton); Grid.SetColumn(settingsButton, 1);

        _sidebar = new Grid
        {
            Width = SidebarWidth,
            Margin = new Thickness(SidebarGap, 6, 0, SidebarGap),
            Background = Palette.Get("AcrylicInAppFillColorDefaultBrush"),
            BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 32),
        };
        _sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _sidebarGlow = new Border
        {
            Background = Palette.Get("SidebarHoverBrush"), CornerRadius = new CornerRadius(11), Opacity = 0, IsHitTestVisible = false,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) },
        };
        Grid.SetRowSpan(_sidebarGlow, 3);
        _sidebar.Children.Add(_sidebarGlow);
        _sidebar.Tapped += OnSidebarTapped;
        var searchRow = new Grid { Margin = new Thickness(8, 12, 12, 10), ColumnSpacing = 4 };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.Children.Add(_homeButton);
        searchRow.Children.Add(_search); Grid.SetColumn(_search, 1);
        _sidebar.Children.Add(searchRow);
        _treeScroll = new ScrollViewer { Content = _tree };
        _sidebar.Children.Add(_treeScroll); Grid.SetRow(_treeScroll, 1);
        _sidebar.Children.Add(commands); Grid.SetRow(commands, 2);
        // These keep their width while the sidebar stretches, which leaves the new strip on the right to the arrow.
        foreach (var part in new FrameworkElement[] { searchRow, _treeScroll, commands })
        {
            part.HorizontalAlignment = HorizontalAlignment.Left;
            part.Width = SidebarWidth - 2 - part.Margin.Left - part.Margin.Right; // 2: the border
        }
        // A real button, so the keyboard and screen readers can expand the sidebar too. Without the mouse on the sidebar
        // it lets clicks through, to the page name a finger taps there.
        _sidebarArrow = new Button
        {
            Content = new FontIcon { Glyph = "\uE76C", FontSize = 12, Foreground = Palette.TextSecondary },
            Width = 16, Height = 48, MinWidth = 0, Padding = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0, IsHitTestVisible = false,
            OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) },
        };
        ToolTipService.SetToolTip(_sidebarArrow, ExpandTip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_sidebarArrow, ExpandTip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_sidebarArrow, "ExpandButton");
        _sidebarArrow.Click += (_, _) => ShowView(View.Explorer);
        _sidebarArrow.GotFocus += (_, _) => { if (_sidebarArrow.FocusState == FocusState.Keyboard) _sidebarArrow.Opacity = 1; };
        _sidebarArrow.LostFocus += (_, _) => { if (!_sidebarHinted) _sidebarArrow.Opacity = 0; };
        Grid.SetRowSpan(_sidebarArrow, 3);
        _sidebar.Children.Add(_sidebarArrow);

        // ---------------- content
        var host = new Grid();
        host.Children.Add(_home);
        host.Children.Add(_editor);
        host.Children.Add(_explorer);
        host.Children.Add(_settings);
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _bars = new StackPanel { Children = { _updateBar, _info } };
        content.Children.Add(_bars);
        // A closed bar still takes up its margin, which left an empty strip under the title bar.
        foreach (var bar in new[] { _updateBar, _info })
        {
            bar.Visibility = Visibility.Collapsed;
            bar.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => bar.Visibility = bar.IsOpen ? Visibility.Visible : Visibility.Collapsed);
        }
        content.Children.Add(host); Grid.SetRow(host, 1);

        // The sidebar floats over the content, which runs to the window's edge underneath and keeps clear of it.
        _sidebarHost = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Colors.Transparent), Children = { _sidebar } };
        _sidebarSlide = new EdgeSlide(_sidebarHost);
        _sidebarHost.PointerEntered += (_, e) => HintSidebar(e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch);
        _sidebarHost.PointerExited += (_, _) => HintSidebar(false);
        _sidebarHost.PointerEntered += (_, _) => _peekEnd.Stop();
        _sidebarHost.PointerExited += (_, _) => { if (_sidebarPeek) KeepPeekFor(500); };
        _sidebarHost.PointerWheelChanged += (sender, e) => { if (_sidebarPeek) OnEdgeWheel(sender, e); };
        // The background makes empty parts of the page report the mouse too.
        _wheelHost = new Grid { Children = { _wheel }, Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, -10000, 20000, 30000) } };
        _body = new Grid { Background = new SolidColorBrush(Colors.Transparent), Children = { content, _edgeStrip, _wheelHost, _sidebarHost } };
        _body.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(FitEdgeStrip), true);
        _body.AddHandler(UIElement.PointerEnteredEvent, new PointerEventHandler(FitEdgeStrip), true);
        _body.SizeChanged += (_, e) => { UpdateSidebarLayout(); _wheel.FitHeight(e.NewSize.Height); };

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Children.Add(_titleBar);
        _root.Children.Add(_body); Grid.SetRow(_body, 1);
        _root.Background = Palette.WindowBackground; // solid slate in light mode, Mica shows through in dark mode
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += OnEscape;
        _root.KeyboardAccelerators.Add(escape);
        _root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // no "Esc" tooltip over the window
        Content = _root;

        ApplyTheme(App.Library.Store.GetSetting(ThemeSetting));
        _root.ActualThemeChanged += (_, _) => { Palette.Apply(_root.ActualTheme == ElementTheme.Dark); UpdateCaptionButtonColors(); };
        _root.Loaded += (_, _) => Palette.Apply(_root.ActualTheme == ElementTheme.Dark);
        UpdateCaptionButtonColors();
        _sidebarOpen = App.Library.Store.GetSetting(SidebarSetting) != "0";
        UpdateSidebarLayout();

        var dq = DispatcherQueue.GetForCurrentThread();
        _infoTimer = dq.CreateTimer();
        _infoTimer.Interval = TimeSpan.FromSeconds(7);
        _infoTimer.IsRepeating = false;
        _infoTimer.Tick += (_, _) => _info.IsOpen = false;

        _backupTimer = dq.CreateTimer();
        _backupTimer.Interval = TimeSpan.FromMinutes(10);
        _backupTimer.IsRepeating = true;
        _backupTimer.Tick += (_, _) => _ = AutoBackupAsync();
        _backupTimer.Start();
        dq.TryEnqueue(DispatcherQueuePriority.Low, () => _ = AutoBackupAsync());

        SetUpUpdateCheck(dq);

        Closed += (_, _) =>
        {
            foreach (var t in new[] { _rescanTimer, _pollTimer, _backupTimer, _infoTimer }) t?.Stop();
            _watcher?.Dispose();
            _editor.Shutdown(); // saves while the library is still open
            App.Library.Dispose();
            if (_restartOnClose && Environment.ProcessPath is { } exe)
            {
                try { Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = false }); }
                catch (Exception ex) { App.Log("Restart failed: " + ex.Message); }
            }
            // Everything is on disk. End here rather than let the window's leftovers run on without it: a menu that was
            // still opening crashed Quill on the way out.
            TerminateProcess(GetCurrentProcess(), 0);
        };

        // A sync app (Google Drive, OneDrive, Dropbox) brought in another PC's edit to a page while it was open here.
        App.Library.Store.SaveConflict = (title, copy) => dq.TryEnqueue(() =>
        {
            BuildTree();
            ShowMessage($"\"{title}\" was also changed on another device. That version was kept as a separate page, \"{copy}\".",
                InfoBarSeverity.Warning);
        });

        SeedIfEmpty();
        BuildTree();
        OpenStartPage();
        WatchLibraryFolder(dq);

        if (App.Library.Migration is { } m)
            ShowMessage($"Your notes are now regular folders and files in {App.Library.RootPath}, so you can see them in File Explorer. " +
                        $"Moved {m.Pages} page(s); the old database is kept at {m.OldDatabaseKeptAt}.", InfoBarSeverity.Informational);
        if (App.Library.Store.UnreadableFiles.Count > 0)
        {
            var unreadable = App.Library.Store.UnreadableFiles;
            var online = unreadable.Count(NotebookStore.IsOnlineOnlyFile);
            ShowMessage(online == unreadable.Count
                ? $"{online} page(s) are stored online only and couldn't be downloaded. Check your internet connection and your sync app; they'll appear once they download."
                : $"Couldn't read {unreadable.Count} page file(s), e.g. {unreadable[0]}. They were left as they are.", InfoBarSeverity.Warning);
        }
        ShowCrashNotice();
        _root.Loaded += OfferTour;
    }

    /// <summary>If Quill closed because of an error since the crash logs were last opened, say so once.</summary>
    private void ShowCrashNotice()
    {
        var store = App.Library.Store;
        var seen = DateTime.TryParse(store.GetSetting(CrashLogSeenSetting), null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
        var count = CrashLog.CountFatalSince(seen);
        if (count == 0) return;
        store.SetSetting(CrashLogSeenSetting, DateTime.Now.ToString("O"));
        ShowMessage(count == 1
            ? "Quill closed unexpectedly last time. A crash log was saved: Settings → Crash logs → View."
            : $"Quill closed unexpectedly {count} times. Crash logs were saved: Settings → Crash logs → View.", InfoBarSeverity.Warning);
    }

    private async Task ShowCrashLogsAsync()
    {
        App.Library.Store.SetSetting(CrashLogSeenSetting, DateTime.Now.ToString("O"));
        await CrashLogViewer.ShowAsync(_dialogs, ShowMessage);
    }

    // =====================================================================================  shell: views, sidebar, theme

    private void ShowView(View view, bool animate = true)
    {
        _flipTo = null;
        if (view != View.Editor)
        {
            _editor.Save();
            _editor.RefreshPreviewsInBackground(); // so the page's thumbnail shows what was just written
        }
        _view = view;
        UpdateSidebarLayout();
        if (view is View.Home or View.Editor) _backView = view;
        _home.Visibility = view == View.Home ? Visibility.Visible : Visibility.Collapsed;
        _editor.Visibility = view == View.Editor ? Visibility.Visible : Visibility.Collapsed;
        _explorer.Visibility = view == View.Explorer ? Visibility.Visible : Visibility.Collapsed;
        _settings.Visibility = view == View.Settings ? Visibility.Visible : Visibility.Collapsed;
        _explorer.CloseTip = _backView == View.Home ? "Back to Home" : "Back to the page";
        _homeButton.Background = view == View.Home ? Palette.Get("SubtleFillColorSecondaryBrush") : new SolidColorBrush(Colors.Transparent);
        if (view == View.Home) _home.Refresh();
        UpdateTitleBar();

        FrameworkElement shown = view switch { View.Home => _home, View.Explorer => _explorer, View.Settings => _settings, _ => _editor };
        if (view == View.Explorer)
        {
            NavItem? folder = null;
            if (_currentSectionId is not null && App.Library.Store.GetSection(_currentSectionId) is { } s)
                folder = new NavItem(NavKind.Section, s.Id, s.Title);
            _explorer.Show(folder);
        }
        if (view == View.Settings) _settings.Refresh();
        if (animate) Animate(shown, fromX: 0, fromY: 24);
    }

    /// <summary>The open page's name beside "Quill". Only while the page is showing, and not when it's right below, at the top left.</summary>
    private void UpdateTitleBar()
    {
        var page = _view == View.Editor && !_editor.HeaderInCorner ? _editor.Page : null;
        var name = page?.DisplayTitle ?? "";
        if (name.Length > 60) name = name[..59].TrimEnd() + "…"; // leave room for the window buttons
        if (_titleBar.Subtitle != name) _titleBar.Subtitle = name;
    }

    private const string ExpandTip = "Expand to full window";

    private const double OpenSidebarInset = SidebarGap + SidebarWidth + SidebarHint + 4;

    private bool SidebarCoversPage => _body.ActualWidth is > 0 and < SidebarOverlapWidth;

    /// <summary>The button at the top left. The expanded explorer stands in for the sidebar, so there it goes back to that.</summary>
    private void ToggleSidebar()
    {
        if (_view == View.Explorer)
        {
            ShowView(_backView);
            SetSidebarOpen(true);
        }
        else SetSidebarOpen(!_sidebarOpen);
    }

    /// <summary>Escape leaves the expanded explorer, unless a menu, dialog or search list is open and takes it first.</summary>
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (_view != View.Explorer || VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).Any(p => p.Child is not ToolTip)) return;
        e.Handled = true;
        ShowView(_backView);
    }

    /// <param name="remember">False when it only gets out of the way, so Quill still opens with it next time.</param>
    private void SetSidebarOpen(bool open, bool remember = true)
    {
        _sidebarOpen = open;
        _sidebarPeek = false;
        if (remember) App.Library.Store.SetSetting(SidebarSetting, open ? "1" : "0");
        UpdateSidebarLayout();
    }

    /// <summary>
    /// Shows the sidebar or the strip at the window's edge that flips pages, and keeps the page, Home and Settings clear
    /// of them. The expanded explorer has the whole window to itself.
    /// </summary>
    private void UpdateSidebarLayout()
    {
        var full = _view == View.Explorer;
        var open = _sidebarOpen && !full;
        var strip = !open && (_view is View.Editor or View.Home);
        _sidebarPeek &= strip;
        var showing = open || _sidebarPeek;
        var inset = full || (open && SidebarCoversPage) ? 0 : open ? OpenSidebarInset : strip ? EdgeStripWidth : 0;
        ShowSidebar(showing, slide: !full);
        // While it is only out for a moment, scrolling goes through the pages (see OnEdgeWheel) instead of moving the list.
        // A pen bar docked on the left moves over to the sidebar's right side, where it is when the sidebar is open.
        _editor.ShiftLeftBar(_sidebarPeek ? OpenSidebarInset - EdgeStripWidth : 0, slide: inset == _leftInset);
        _treeScroll.VerticalScrollMode = _sidebarPeek ? ScrollMode.Disabled : ScrollMode.Auto;
        if (!showing) HintSidebar(false);
        if (!strip) { _wheel.Dismiss(); _edgeHover.Stop(); }
        _edgeStrip.Visibility = strip ? Visibility.Visible : Visibility.Collapsed;

        _leftInset = inset;
        _editor.SetLeftInset(inset);
        _home.Padding = _settings.Padding = _bars.Padding = new Thickness(inset, 0, 0, 0);
    }

    private double _leftInset;
    private bool? _sidebarShown; // null until the first layout
    private readonly EdgeSlide _sidebarSlide;

    /// <summary>Slides the sidebar in from the window's edge or out past it, in step with a pen bar that moves aside for it.</summary>
    private void ShowSidebar(bool show, bool slide)
    {
        if (_sidebarShown == show && (slide || show)) return;
        slide &= _sidebarShown is not null;
        _sidebarShown = show;
        _sidebarHost.IsHitTestVisible = show;
        if (show || !slide) _sidebarHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        var x = show ? 0 : -OpenSidebarInset;
        if (!slide) _sidebarSlide.Jump(x);
        else if (show) _sidebarSlide.To(x);
        else _sidebarSlide.To(x, leaving: true, done: () => _sidebarHost.Visibility = Visibility.Collapsed);
    }

    /// <summary>
    /// Stretches the sidebar outwards a little, lightens it and shows an arrow while the mouse is over it, hinting that it opens up.
    /// </summary>
    private void HintSidebar(bool on)
    {
        if (_sidebarHinted == on) return;
        _sidebarHinted = on;
        _sidebarGlow.Opacity = _sidebarArrow.Opacity = on ? 1 : 0;
        _sidebarArrow.IsHitTestVisible = on;
        var stretch = new DoubleAnimation
        {
            To = SidebarWidth + (on ? SidebarHint : 0), Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(stretch, _sidebar);
        Storyboard.SetTargetProperty(stretch, "Width");
        new Storyboard { Children = { stretch } }.Begin();
    }

    private bool _sidebarHinted;

    /// <summary>A click on the sidebar that isn't on one of its controls or rows (those handle their own) expands it.</summary>
    private void OnSidebarTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.Handled) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != _sidebar; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase or AutoSuggestBox or ScrollBar) return;
        e.Handled = true;
        ShowView(View.Explorer);
    }

    // ------------------------------------------------------------------ flipping pages at the left edge

    /// <summary>Where the page wheel starts: the window's edge, or right of a pen bar docked on the left.</summary>
    private double EdgeStart => _view == View.Editor && _editor.LeftBarWidth is > 0 and var bar ? EdgeStripWidth + bar + 6 : 0;

    /// <summary>
    /// Widens the strip while a mouse or touchpad points near the left edge, over the page's empty margin. A pen or
    /// finger keeps the narrow one, so writing there still works.
    /// </summary>
    private void FitEdgeStrip(object sender, PointerRoutedEventArgs e)
    {
        if (_edgeStrip.Visibility != Visibility.Visible) return;
        var width = EdgeStripWidth;
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            var margin = (_body.ActualWidth - PageLayout.ContentWidth * _editor.ZoomFactor) / 2 - 40; // 40: the blocks' handles
            var reach = _view == View.Editor && EdgeStart == 0 ? Math.Clamp(margin, EdgeStripWidth, EdgeStripReach) : EdgeStripWidth;
            var at = e.GetCurrentPoint(_body);
            if (at.Position.X < reach && !at.Properties.IsLeftButtonPressed) width = reach;
            if (at.Position.X >= reach)
            {
                _edgeHover.Stop();
                _edgePeeked = false;
            }
            else if (at.Properties.IsLeftButtonPressed) _edgeHover.Stop(); // dragging the pen bar or selecting text
            else if (!_edgePeeked && !_edgeHover.IsRunning && !_sidebarPeek && _wheel.Visibility != Visibility.Visible) _edgeHover.Start();
        }
        if (_edgeStrip.Width != width) _edgeStrip.Width = width;
    }

    /// <summary>The wheel already showed itself since the mouse came to the edge, so it doesn't come back until scrolled.</summary>
    private bool _edgePeeked;

    private static bool EdgeShowsPanel => App.Library.Store.GetSetting(EdgePickerSetting) == "panel";

    /// <summary>Shows the page wheel at rest, or the sidebar, as a hint that scrolling here goes through the pages.</summary>
    private void PeekPages()
    {
        if (_edgeStrip.Visibility != Visibility.Visible || FlipPageId is not { } page) return;
        _edgePeeked = true;
        if (EdgeShowsPanel) PeekSidebar();
        else Wheel().Turn(PageFlip.Around(App.Library.Store, page, PageWheel.Reach), 0);
    }

    /// <summary>The page wheel, placed clear of the pen bar.</summary>
    private PageWheel Wheel()
    {
        if (_wheelHost.Margin.Left != EdgeStart) _wheelHost.Margin = new Thickness(EdgeStart, 0, 0, 0);
        return _wheel;
    }

    /// <summary>Slides the hidden sidebar out over the page until the pointer leaves it.</summary>
    private void PeekSidebar()
    {
        if (!_sidebarPeek)
        {
            _sidebarPeek = true;
            UpdateSidebarLayout();
        }
        if (!_sidebarHinted) KeepPeekFor(1500); // the pointer isn't on it yet, or it is a finger
    }

    private void KeepPeekFor(int ms)
    {
        _peekEnd.Stop();
        _peekEnd.Interval = TimeSpan.FromMilliseconds(ms);
        _peekEnd.Start();
    }

    private void EndSidebarPeek()
    {
        if (!_sidebarPeek) return;
        // Stay while one of its menus is open, while typing in its search box, and while the pen bar beside it is in use.
        var typing = FocusManager.GetFocusedElement(_root.XamlRoot) is TextBox && _search.FocusState != FocusState.Unfocused;
        if (typing || _editor.IsPointerOnBar || _edgeDragY is not null || VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot).Any(p => p.Child is not ToolTip))
        {
            KeepPeekFor(500);
            return;
        }
        _sidebarPeek = false;
        _tree.ShowProgress(null, 0);
        UpdateSidebarLayout();
    }

    private void OnEdgeWheel(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        var wheel = e.GetCurrentPoint(null).Properties;
        // A touchpad mixes in a little sideways movement, which would keep starting the scroll again.
        if (!wheel.IsHorizontalMouseWheel) ScrollPages(-wheel.MouseWheelDelta);
    }

    private void OnEdgePressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !_edgeStrip.CapturePointer(e.Pointer)) return;
        e.Handled = true;
        _edgeDragY = e.GetCurrentPoint(_body).Position.Y;
        PeekPages();
    }

    private void EndEdgeDrag()
    {
        if (_edgeDragY is null) return;
        _edgeDragY = null;
        _flip.Reset();
        _wheel.Settle();
        _tree.ShowProgress(null, 0);
    }

    /// <summary>Dragging up or down the left edge turns the wheel with it.</summary>
    private void OnEdgeDragged(object sender, PointerRoutedEventArgs e)
    {
        if (_edgeDragY is not { } from) return;
        var y = e.GetCurrentPoint(_body).Position.Y;
        var delta = (int)((from - y) * EdgeDragScale);
        if (delta == 0) return; // too small to count yet: keep measuring from the same spot
        _edgeDragY = y;
        ScrollPages(delta);
    }

    /// <summary>
    /// With the sidebar hidden, scrolling at the left edge flips through the folder's pages, then the notebook's folders.
    /// On Home it carries on from the last page that was open.
    /// </summary>
    /// <param name="delta">Movement in mouse wheel units, positive for the next page.</param>
    private void ScrollPages(int delta)
    {
        if (delta == 0 || FlipPageId is not { } page) return;
        var forward = delta > 0;
        var store = App.Library.Store;
        if (PageFlip.Neighbour(store, page, forward) is not { } next)
        {
            _flip.Reset();
            if (EdgeShowsPanel) PeekSidebar();
            else Wheel().Turn(PageFlip.Around(store, page, PageWheel.Reach), forward ? 1 : -1);
            return;
        }
        if (!_flip.Scroll(delta, next.OtherFolder, Environment.TickCount64))
        {
            if (EdgeShowsPanel)
            {
                PeekSidebar();
                _tree.ShowProgress(next.Page.Id, Math.Abs(_flip.Progress));
            }
            else Wheel().Turn(PageFlip.Around(store, page, PageWheel.Reach), _flip.Progress);
            return;
        }
        FlipTo(next.Page.Id, forward ? 1 : -1);
    }

    /// <summary>
    /// The page the wheel was turned to, until it is opened: how many flips from the open one it is, and which that was.
    /// </summary>
    private (string PageId, int Offset, string? From)? _flipTo;
    private long _lastFlip = long.MinValue / 2;
    /// <summary>Flips closer together than this are on the way to a page further on, so only the last one is opened.</summary>
    private const int FlipRestMs = 300;
    /// <summary>Runs from a quick flip until the wheel has rested on its page.</summary>
    private readonly DispatcherQueueTimer _flipRest = DispatcherQueue.GetForCurrentThread().CreateTimer();

    /// <summary>The page that scrolling goes on from: the open one, or the one about to be.</summary>
    private string? FlipPageId => _flipTo is { } to && to.From == _editor.Page?.Id ? to.PageId : _editor.Page?.Id;

    /// <summary>Opens a page on the page wheel, <paramref name="offset"/> flips from the open one, and turns the wheel to it.</summary>
    private void FlipTo(string pageId, int offset)
    {
        _flip.Reset();
        if (EdgeShowsPanel)
        {
            if (!OpenFlipped(pageId, offset)) return;
            PeekSidebar();
            _tree.FinishProgress(pageId);
            return;
        }
        // Opening a page keeps this thread busy for a moment. The wheel turns without it, but only once it has been set
        // going, so that goes first and the page follows as soon as the frame with it is on its way to the screen.
        var before = FlipPageId == _flipTo?.PageId ? _flipTo?.Offset ?? 0 : 0;
        Wheel().Flip(PageFlip.Around(App.Library.Store, pageId, PageWheel.Reach), offset);
        _flipTo = (pageId, before + offset, _editor.Page?.Id);
        var quick = Environment.TickCount64 - _lastFlip < FlipRestMs;
        _lastFlip = Environment.TickCount64;
        _flipRest.Stop();
        CompositionTarget.Rendering -= OnFlipFrame;
        if (quick) _flipRest.Start();
        else CompositionTarget.Rendering += OnFlipFrame;
    }

    private void OnFlipFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFlipFrame;
        DispatcherQueue.TryEnqueue(OpenFlipTarget);
    }

    private void OpenFlipTarget()
    {
        if (_flipTo is not { } to) return;
        _flipTo = null;
        if (to.From != _editor.Page?.Id) return; // another page was opened meanwhile
        if (!OpenFlipped(to.PageId, to.Offset) && _editor.Page is { } still)
            Wheel().Flip(PageFlip.Around(App.Library.Store, still.Id, PageWheel.Reach), -to.Offset);
    }

    /// <summary>Opens a page that was flipped to and slides it in. False if it couldn't be opened (OpenPage said why).</summary>
    private bool OpenFlipped(string pageId, int offset)
    {
        OpenPage(pageId);
        if (_editor.Page?.Id != pageId) return false;
        if (_view != View.Editor) ShowView(View.Editor, animate: false);
        if (offset != 0) Animate(_editor.PageView, fromX: 0, fromY: offset > 0 ? 24 : -24);
        return true;
    }

    private AutoSuggestBox BuildSearchBox()
    {
        var box = new AutoSuggestBox { PlaceholderText = "Search notes and handwriting", QueryIcon = new SymbolIcon(Symbol.Find) };
        box.TextChanged += OnSearchTextChanged;
        box.QuerySubmitted += OnSearchSubmitted;
        return box;
    }

    /// <summary>New and import for the expanded explorer, which hides the sidebar and its New button.</summary>
    private DropDownButton BuildExplorerNewButton()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        AddItem(menu, "New page", "\uE8A5", async () => await NewPageAsync());
        AddItem(menu, "New notebook", "\uE82D", async () => await NewNotebookAsync());
        AddItem(menu, "New folder", "\uE8F4", async () => await NewSectionAsync(null));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddItem(menu, "Import PDF…", "\uEA90", async () => await ImportPdfAsync());
        AddItem(menu, "Import Markdown…", "\uE8B5", async () => await ImportMarkdownAsync());
        return new DropDownButton { Content = "New", Flyout = menu };
    }

    /// <summary>A short slide-and-fade in, like Windows 11's own panes.</summary>
    private static void Animate(FrameworkElement element, double fromX, double fromY)
    {
        if (element.RenderTransform is not TranslateTransform t) element.RenderTransform = t = new TranslateTransform();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard();
        void Add(DependencyObject target, string property, double from, double to)
        {
            var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(220), EasingFunction = ease };
            Storyboard.SetTarget(a, target);
            Storyboard.SetTargetProperty(a, property);
            sb.Children.Add(a);
        }
        Add(t, "X", fromX, 0);
        Add(t, "Y", fromY, 0);
        Add(element, "Opacity", 0, 1);
        sb.Begin();
    }

    private void ApplyTheme(string? theme)
    {
        _root.RequestedTheme = theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        Palette.Apply(_root.RequestedTheme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => _root.IsLoaded ? _root.ActualTheme == ElementTheme.Dark : Application.Current.RequestedTheme == ApplicationTheme.Dark,
        });
        UpdateCaptionButtonColors();
    }

    /// <summary>Minimize / maximize / close drawn by Windows over our title bar, coloured to match the app theme.</summary>
    private void UpdateCaptionButtonColors()
    {
        var tb = AppWindow.TitleBar;
        var dark = _root.ActualTheme == ElementTheme.Dark;
        var fg = dark ? Colors.White : Colors.Black;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = fg;
        tb.ButtonHoverForegroundColor = fg;
        tb.ButtonPressedForegroundColor = fg;
        tb.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x80, 0, 0, 0);
        tb.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0F, 0, 0, 0);
        tb.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0A, 0, 0, 0);
    }

    // =====================================================================================  the tour

    private TourOverlay? _tour;

    /// <summary>Opens the tour the first time Quill starts with it. UI tests start it from Settings instead.</summary>
    private void OfferTour(object sender, RoutedEventArgs e)
    {
        _root.Loaded -= OfferTour;
        if (App.Library.Store.GetSetting(TourSeenSetting) is not null || Environment.GetEnvironmentVariable("QUILL_UI_TEST") == "1") return;
        StartTour();
    }

    private void StartTour()
    {
        if (_tour is not null) return;
        App.Library.Store.SetSetting(TourSeenSetting, "1");
        var (view, sidebar) = (_view is View.Home or View.Editor ? _view : _backView, _sidebarOpen);
        _tour = new TourOverlay(TourSteps());
        _tour.Closed += () =>
        {
            _root.Children.Remove(_tour);
            _tour = null;
            _wheel.Dismiss();
            SetSidebarOpen(sidebar, remember: false);
            ShowView(view, animate: false);
        };
        Grid.SetRowSpan(_tour, 2);
        _root.Children.Add(_tour);
    }

    private TourStep[] TourSteps()
    {
        void ShowPage()
        {
            if (_view != View.Editor) ShowView(View.Editor, animate: false);
            if (_sidebarOpen && SidebarCoversPage) SetSidebarOpen(false, remember: false);
        }
        void ShowTop() { ShowPage(); _editor.ScrollToTop(); }
        void ShowSidebar()
        {
            _wheel.Dismiss();
            ShowPage();
            SetSidebarOpen(true, remember: false);
            if (_editor.Page is { } page) _tree.Reveal(page.Id);
        }
        return new TourStep[]
        {
            new("Type, or just write", "Keys type. Touch the page with your pen and a writing area opens right there. A one-minute look around?", TourScenes.TypeOrWrite)
            {
                Enter = ShowTop,
            },
            new("Next to text, or over it", "This button switches between writing in areas next to your text and writing right on top of it.", TourScenes.NextToOrOver)
            {
                Keys = new[] { (ToolShortcuts.WriteOverText, "Switch, when you're not typing") },
                Enter = ShowTop, Target = to => TourOverlay.BoundsOf(_editor.PenBar.WriteOverTextTarget, to),
            },
            new("Drag ink with its text", "Writing over text sticks to it. Drag the blue grip that appears on the left and both move together. Every other block has a grip here too.", TourScenes.DragInk)
            {
                Enter = ShowTop, Target = _editor.GripsBounds,
            },
            new("Buttons in every writing area", "They're at its bottom right. Point at the area and a + shows up too, for more room.", TourScenes.AreaButtons)
            {
                Enter = () => { ShowPage(); _editor.ShowWritingArea(); }, Target = _editor.WritingAreaBounds,
            },
            new("Markdown and slash commands", "Type / on any line for every kind of block, like code or a LaTeX equation. Or start the line with:", TourScenes.MarkdownAndSlash)
            {
                Keys = new[] { ("#", "Heading"), ("-", "List"), ("[]", "Checklist"), ("```", "Code"), ("$$", "Math"), (">", "Quote") },
                Enter = ShowTop, Target = _editor.FirstTextBounds,
            },
            new("Bring in a PDF", "The arrow beside New page imports a PDF or Markdown file. Write on the pages, resize them, or add blank ones in between.", TourScenes.ImportPdf)
            {
                Enter = ShowSidebar, Target = to => TourOverlay.BoundsOf(_newMenuButton, to),
            },
            new("Export it again", "The \u22EF beside a page, folder or notebook saves it as PDF or Markdown. The \u22EF on a PDF page saves only the pages you pick.", TourScenes.Export)
            {
                Enter = ShowSidebar, Target = to => _editor.Page is { } page ? TourOverlay.BoundsOf(_tree.MoreButton(page.Id), to) : null,
            },
            new("Flip through your notes", "Hide the sidebar, point at the left edge and scroll. With a finger, drag up or down the edge. You can replay this tour from Settings.", TourScenes.Flip)
            {
                Enter = () => { ShowPage(); SetSidebarOpen(false, remember: false); },
                Hold = PeekPages, // the real wheel, or the sidebar if that's what shows there
                Target = to => TourOverlay.BoundsOf(_edgeStrip, to),
                Gap = 280, // clear of the page wheel
            },
        };
    }

    // =====================================================================================  settings page

    private void RegisterSettings()
    {
        var store = App.Library.Store;

        SettingsView.Register("General", 0, () => SettingsView.Group(
            SettingsView.Choice("When Quill opens", null,
                new[] { "Home", "Last page I had open" },
                () => store.GetSetting(LaunchSetting) == "last" ? 1 : 0,
                i => store.SetSetting(LaunchSetting, i == 1 ? "last" : "home"), "\uE7E8"),
            SettingsView.Choice("Flip through pages at the left edge", "What shows while the sidebar is hidden and you point at the left edge. Scrolling goes through your pages in both.",
                new[] { "Page wheel", "Sidebar panel" },
                () => EdgeShowsPanel ? 1 : 0,
                i => store.SetSetting(EdgePickerSetting, i == 1 ? "panel" : "wheel"), "\uE7C3"),
            SettingsView.Choice("Page layout", null, new[] { "Pageless", "Page" },
                () => PageEditor.DefaultPaged ? 1 : 0,
                i => _editor.SetDefaultPaged(i == 1), "\uE8A5"),
            SettingsView.Toggle("Show title and date on page", "Off shows them in the top left corner instead.",
                () => !PageEditor.DefaultHeaderInCorner, v => _editor.SetDefaultHeaderInCorner(!v), "\uE8A1"),
            SettingsView.Choice("App theme", null, new[] { "Use Windows setting", "Light", "Dark" },
                () => store.GetSetting(ThemeSetting) switch { "light" => 1, "dark" => 2, _ => 0 },
                i => { var v = i switch { 1 => "light", 2 => "dark", _ => "system" }; store.SetSetting(ThemeSetting, v); ApplyTheme(v); }, "\uE790"),
            SettingsView.ActionCard("Tour", "How writing, shortcuts, PDFs and page flipping work, in about a minute.", "Show", StartTour, "\uE7BE")));

        SettingsView.Register("Pen and ink", 20, () => SettingsView.Group(
            SettingsView.Toggle("Draw with mouse and touch", null,
                () => _editor.Tools.DrawWithMouseAndTouch, v => _editor.Tools.SetDrawWithMouseAndTouch(v), ""),
            SettingsView.Toggle("Write over text", null,
                () => _editor.Tools.WriteOverText, v => _editor.Tools.SetWriteOverText(v), ""),
            SettingsView.Choice("Holding the pen button while writing", null,
                new[] { "Straight line", "Lasso select" },
                () => _editor.Tools.PenButton == PenButtonAction.Lasso ? 1 : 0,
                i => _editor.Tools.SetPenButton(i == 1 ? PenButtonAction.Lasso : PenButtonAction.StraightLine), "\uE76D"),
            SettingsView.Choice("Trim margin", "Space kept below the last stroke when you tap Trim at the bottom of a drawing area.",
                new[] { "Small (24 px)", "Medium (48 px)", "Large (96 px)" },
                () => _editor.Tools.TrimMargin switch { <= 30 => 0, >= 72 => 2, _ => 1 },
                i => _editor.Tools.SetTrimMargin(i switch { 0 => 24f, 2 => 96f, _ => 48f }), "\uE7A8")));

        SettingsView.Register("Keyboard shortcuts", 30, () => new Border
        {
            Padding = new Thickness(16, 12, 16, 14), CornerRadius = new CornerRadius(6),
            Background = Palette.Get("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = Palette.Get("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
            Child = ToolShortcuts.Panel(),
        });

        SettingsView.Register("Notes folder", 40, () => SettingsView.Group(
            NotesFolderCard(),
            SettingsView.ActionCard("Settings and search index", App.Library.DataPath,
                "Open", () => OpenPath(App.Library.DataPath), "")));

        SettingsView.Register("Backups", 60, () =>
        {
            var b = App.Backups;
            var interval = b.IntervalHours switch { 0 => "Off", 1 => "Every hour", 6 => "Every 6 hours", 24 => "Daily", 168 => "Weekly", var h => $"Every {h} hours" };
            var last = b.LastBackup is { } d ? $"last one {d.LocalDateTime:ddd d MMM, h:mm tt}" : "none yet";
            return SettingsView.Group(
                SettingsView.ActionCard("Automatic backups", $"{interval} to {b.BackupFolder}, keeping {b.KeepCount} ({last}).", "Change…",
                    async () => { await BackupSettingsAsync(); _settings.Refresh(); }, ""),
                SettingsView.ActionCard("Back up now", null, "Back up", async () => { await BackupNowAsync(); _settings.Refresh(); }, ""),
                SettingsView.ActionCard("Restore from a backup", null, "Restore…",
                    async () => await RestoreAsync(), ""));
        });

        SettingsView.Register("Crash logs", 90, () =>
        {
            var crashes = CrashLog.List();
            var summary = crashes.Count switch
            {
                0 => "No crashes recorded.",
                1 => $"1 report, {crashes[0].Time:ddd d MMM, h:mm tt}.",
                var count => $"{count} reports, latest {crashes[0].Time:ddd d MMM, h:mm tt}.",
            };
            return SettingsView.Group(
                SettingsView.ActionCard("Crash logs", summary,
                    "View…", async () => { await ShowCrashLogsAsync(); _settings.Refresh(); }, "\uEBE8"),
                SettingsView.ActionCard("Logs folder", CrashLog.Folder, "Open",
                    () => { Directory.CreateDirectory(CrashLog.Folder); OpenPath(CrashLog.Folder); }, "\uE8B7"),
                SettingsView.ActionCard("Clear crash logs", null, "Clear…",
                    async () =>
                    {
                        if (!await _dialogs.ConfirmAsync("Clear crash logs?", "Every saved crash report and the app log will be deleted.", "Clear")) return;
                        var n = CrashLog.Clear();
                        ShowMessage(n == 0 ? "There was nothing to clear." : $"Cleared {n} log file(s).");
                        _settings.Refresh();
                    }, "\uE74D"));
        });

        SettingsView.Register("About", 100, () => SettingsView.Group(
            SettingsView.Card("Quill", UpdateChecker.VersionLabel ?? "Developer build", null, "")));
    }

    // =====================================================================================  messages

    public void ShowMessage(string text, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        _info.Message = text;
        _info.Severity = severity;
        _info.IsOpen = true;
        _infoTimer.Stop();
        if (severity != InfoBarSeverity.Error) _infoTimer.Start();
    }

    private static MenuFlyoutItem AddItem(MenuFlyout menu, string text, string glyph, Action action)
    {
        var it = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        it.Click += (_, _) => action();
        menu.Items.Add(it);
        return it;
    }

    private void OpenPath(string path)
    {
        try { ShellFiles.OpenLocation(path); }
        catch (Exception ex) { ShowMessage("Couldn't open it: " + ex.Message, InfoBarSeverity.Error); }
    }

    private void OpenLocation(NavItem item)
    {
        _editor.Save();
        var path = App.Library.Store.GetPath(item.Id);
        if (path is null) { ShowMessage("That isn't on disk any more.", InfoBarSeverity.Warning); return; }
        OpenPath(path);
    }

    // =====================================================================================  home

    private Button BuildHomeButton()
    {
        var home = new Button
        {
            Content = new FontIcon { Glyph = "\uE80F", FontSize = 15 }, Width = 36, Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch, BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent), // filled while Home is showing (see ShowView)
        };
        ToolTipService.SetToolTip(home, "Home: statistics, recent notes, what's new and feedback");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(home, "Home");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(home, "HomeButton");
        home.Click += (_, _) => ShowView(View.Home);
        return home;
    }

    private static Page CreateWelcomePage(string sectionId)
    {
        var store = App.Library.Store;
        var page = store.CreatePage(sectionId, WelcomeTitle);
        page.Blocks.Clear();
        void Add(BlockType t, string text) => page.Blocks.Add(new Block { PageId = page.Id, Type = t, Text = text });
        Add(BlockType.Paragraph, "Welcome! Quill opens on Home, with your statistics, recent notes and what's new. The Home button at the top of the sidebar brings you back there.");
        Add(BlockType.Paragraph, "Type anywhere to write text. Pick up your pen to write by hand: it opens a drawing area right where you write.");
        Add(BlockType.Heading2, "Shortcuts");
        Add(BlockType.Bullet, "Start a line with # , ## or ### for headings, - for bullets, 1. for numbers, [] for a checklist, > for a quote, ``` for code, --- for a divider.");
        Add(BlockType.Bullet, "Flip the pen to erase. Hold the pen button to lasso, then choose Convert to text.");
        Add(BlockType.Bullet, "Click New page to start a page. The arrow beside it makes a notebook or folder, or imports a PDF or Markdown file.");
        Add(BlockType.Bullet, "Your notebooks are real folders in Documents\\Quill. Right-click anything and choose Open file location.");
        Add(BlockType.Checklist, "Try ticking this box");
        page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Ink, Height = 260 });
        store.SavePage(page);
        return page;
    }

    // =====================================================================================  tree

    private void SeedIfEmpty()
    {
        var store = App.Library.Store;
        if (store.GetNotebooks().Count > 0) return;
        var nb = store.CreateNotebook("My Notebook");
        var sec = store.CreateSection(nb.Id, "Quick Notes");
        CreateWelcomePage(sec.Id);
    }

    private void BuildTree()
    {
        var store = App.Library.Store;
        var roots = new List<NavNode>();
        foreach (var nb in store.GetNotebooks())
        {
            var nbNode = new NavNode(new NavItem(NavKind.Notebook, nb.Id, nb.Title, nb.Color));
            roots.Add(nbNode);
            foreach (var s in store.GetSections(nb.Id))
            {
                var sNode = new NavNode(new NavItem(NavKind.Section, s.Id, s.Title));
                nbNode.Children.Add(sNode);
                foreach (var p in store.GetPages(s.Id))
                    sNode.Children.Add(new NavNode(new NavItem(NavKind.Page, p.Id, p.Title)));
            }
        }
        _tree.SetItems(roots);
        if (_editor.Page is { } open) _tree.SelectedId = open.Id;
        if (_view == View.Explorer) _explorer.Refresh();
        if (_view == View.Home) _home.Refresh();
    }

    private void SaveCollapsed() => App.Library.Store.SetSetting("ui.collapsed", string.Join(",", _tree.Collapsed));

    private void OnTreeItemInvoked(NavItem item)
    {
        switch (item.Kind)
        {
            case NavKind.Page:
                OpenPage(item.Id);
                ShowView(View.Editor);
                if (SidebarCoversPage) SetSidebarOpen(false, remember: false);
                break;
            case NavKind.Section:
                _currentSectionId = item.Id;
                _currentNotebookId = App.Library.Store.GetSection(item.Id)?.NotebookId;
                break;
            default:
                _currentNotebookId = item.Id;
                break;
        }
    }

    private void OpenPage(string id)
    {
        _flipTo = null;
        if (_editor.Page?.Id == id) { _tree.Reveal(id); return; }
        _editor.Save();
        var page = App.Library.Store.LoadPage(id);
        if (page is null)
        {
            ShowMessage(App.Library.Store.IsOnlineOnly(id)
                ? "This page is stored online only and couldn't be downloaded. Check your internet connection and your sync app, then try again."
                : "Couldn't open that page. Its file may be open in another app.", InfoBarSeverity.Warning);
            return;
        }
        _currentSectionId = page.SectionId;
        _currentNotebookId = App.Library.Store.GetSection(page.SectionId)?.NotebookId;
        _editor.LoadPage(page);
        _tree.Reveal(id);
        App.Library.Store.SetSetting("lastPage", id);
    }

    private void OpenStartPage()
    {
        var store = App.Library.Store;
        if (store.GetSetting(LaunchSetting) == "last" && store.GetSetting("lastPage") is { } last && store.GetPageHeader(last) is not null)
        {
            OpenPage(last);
            return;
        }
        // Home, with the last page loaded behind it so the editor is ready when you pick a note.
        OpenFirstPage();
        ShowView(View.Home, animate: false);
    }

    private void OpenFirstPage()
    {
        var store = App.Library.Store;
        var last = store.GetSetting("lastPage");
        if (last is not null && store.GetPageHeader(last) is not null) { OpenPage(last); return; }
        foreach (var nb in store.GetNotebooks())
            foreach (var s in store.GetSections(nb.Id))
                foreach (var p in store.GetPages(s.Id))
                {
                    OpenPage(p.Id);
                    return;
                }
        _editor.LoadPage(null);
    }

    private void ShowContextMenu(NavItem item, FrameworkElement anchor, Point? position)
    {
        var menu = KeptMenus.New();
        switch (item.Kind)
        {
            case NavKind.Notebook:
                AddItem(menu, "New folder", "", async () => await NewSectionAsync(item.Id));
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "", () => OpenLocation(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Export notebook as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export notebook as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete notebook", "", async () => await DeleteAsync(item));
                break;
            case NavKind.Section:
                AddItem(menu, "New page", "", async () => { _currentSectionId = item.Id; await NewPageAsync(); });
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "", () => OpenLocation(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Import Markdown here…", "", async () => { _currentSectionId = item.Id; await ImportMarkdownAsync(); });
                AddItem(menu, "Import PDF here…", "", async () => { _currentSectionId = item.Id; await ImportPdfAsync(); });
                AddItem(menu, "Export folder as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export folder as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete folder", "", async () => await DeleteAsync(item));
                break;
            default:
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "", () => OpenLocation(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddLayoutItem(menu, item);
                var inCorner = _editor.IsHeaderInCorner(item.Id);
                AddItem(menu, inCorner ? "Move title to the page (This document only)" : "Move title to the corner (This document only)", "\uE8A1",
                    () => _editor.SetPageHeaderInCorner(item.Id, !inCorner));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Export page as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export page as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete page", "", async () => await DeleteAsync(item));
                break;
        }
        if (position is { } pt) menu.ShowAt(anchor, new FlyoutShowOptions { Position = pt });
        else menu.ShowAt(anchor);
    }

    /// <summary>
    /// "Switch to paged / pageless (This document only)": this note's own layout, over the default in Settings, so it
    /// stays as picked when the default changes. Saved in its file.
    /// </summary>
    private void AddLayoutItem(MenuFlyout menu, NavItem item)
    {
        var store = App.Library.Store;
        var header = _editor.Page?.Id == item.Id ? _editor.Page : store.GetPageHeader(item.Id);
        if (header is null) return;
        var paged = header.Paged ?? PageEditor.DefaultPaged;
        AddItem(menu, paged ? "Switch to pageless (This document only)" : "Switch to paged (This document only)",
            paged ? "\uE8A4" : "\uE8A5", () =>
            {
                var choice = !paged;
                if (_editor.Page?.Id == item.Id) { _editor.SetPagePaged(choice); return; }
                if (store.LoadPage(item.Id) is not { } page) return;
                page.Paged = choice;
                store.SavePage(page, touch: false);
            });
    }

    // =====================================================================================  create / rename / delete

    private string EnsureSection()
    {
        var store = App.Library.Store;
        if (_currentSectionId is not null && store.GetSection(_currentSectionId) is not null) return _currentSectionId;
        var nb = (_currentNotebookId is not null ? store.GetNotebook(_currentNotebookId) : null)
                 ?? store.GetNotebooks().FirstOrDefault() ?? store.CreateNotebook("My Notebook");
        var sec = store.GetSections(nb.Id).FirstOrDefault() ?? store.CreateSection(nb.Id, "Quick Notes");
        _currentSectionId = sec.Id;
        return sec.Id;
    }

    private async Task NewPageAsync()
    {
        var sectionId = EnsureSection();
        _editor.Save();
        var page = App.Library.Store.CreatePage(sectionId);
        BuildTree();
        OpenPage(page.Id);
        ShowView(View.Editor);
        _editor.FocusTitleIfEmpty();
        await Task.CompletedTask;
    }

    private async Task NewNotebookAsync()
    {
        var name = await _dialogs.PromptAsync("New notebook", "", "Create", "Notebook name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var nb = App.Library.Store.CreateNotebook(name);
        var sec = App.Library.Store.CreateSection(nb.Id, "General");
        _currentSectionId = sec.Id;
        _currentNotebookId = nb.Id;
        await NewPageAsync();
    }

    private async Task NewSectionAsync(string? notebookId)
    {
        var store = App.Library.Store;
        notebookId ??= _currentNotebookId is not null && store.GetNotebook(_currentNotebookId) is not null ? _currentNotebookId : null;
        notebookId ??= _currentSectionId is not null ? store.GetSection(_currentSectionId)?.NotebookId : null;
        notebookId ??= (store.GetNotebooks().FirstOrDefault() ?? store.CreateNotebook("My Notebook")).Id;
        var name = await _dialogs.PromptAsync("New folder", "", "Create", "Folder name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var sec = store.CreateSection(notebookId, name);
        _currentSectionId = sec.Id;
        _currentNotebookId = notebookId;
        await NewPageAsync();
    }

    private async Task RenameAsync(NavItem item)
    {
        var name = await _dialogs.PromptAsync("Rename", item.Title, "Rename");
        if (name is null) return;
        var store = App.Library.Store;
        try
        {
            switch (item.Kind)
            {
                case NavKind.Notebook:
                    var nb = store.GetNotebook(item.Id)!;
                    nb.Title = name;
                    store.SaveNotebook(nb);
                    break;
                case NavKind.Section:
                    var s = store.GetSection(item.Id)!;
                    s.Title = name;
                    store.SaveSection(s);
                    break;
                case NavKind.Page:
                    if (_editor.Page?.Id == item.Id)
                    {
                        _editor.Page.Title = name;
                        _editor.MarkDirty();
                        _editor.Save();
                        _editor.LoadPage(App.Library.Store.LoadPage(item.Id));
                    }
                    else if (store.GetPageHeader(item.Id) is { } p)
                    {
                        p.Title = name;
                        store.SavePageHeader(p);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't rename it: " + ex.Message, InfoBarSeverity.Error);
        }
        BuildTree();
    }

    private async Task DeleteAsync(NavItem item)
    {
        var what = item.Kind switch
        {
            NavKind.Notebook => "this notebook and all its folders and pages",
            NavKind.Section => "this folder and all its pages",
            _ => "this page",
        };
        if (!await _dialogs.ConfirmAsync($"Delete \"{item.DisplayTitle}\"?", $"This moves {what} to the Recycle Bin.", "Delete"))
            return;
        var store = App.Library.Store;
        var openPage = _editor.Page;
        bool affectsOpen = openPage is not null && (item.Id == openPage.Id || item.Id == openPage.SectionId ||
            (item.Kind == NavKind.Notebook && store.GetSection(openPage.SectionId)?.NotebookId == item.Id));
        if (affectsOpen) _editor.LoadPage(null);
        try
        {
            switch (item.Kind)
            {
                case NavKind.Notebook: store.DeleteNotebook(item.Id); break;
                case NavKind.Section: store.DeleteSection(item.Id); break;
                default: store.DeletePage(item.Id); break;
            }
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't delete it: " + ex.Message, InfoBarSeverity.Error);
        }
        if (_currentSectionId == item.Id) _currentSectionId = null;
        if (_currentNotebookId == item.Id) _currentNotebookId = null;
        BuildTree();
        if (affectsOpen) OpenFirstPage();
    }

    // =====================================================================================  library folder

    /// <summary>Picks up notebooks, folders and pages that were added, renamed, moved or deleted in File Explorer.</summary>
    private void WatchLibraryFolder(Microsoft.UI.Dispatching.DispatcherQueue dq)
    {
        _rescanTimer = dq.CreateTimer();
        _rescanTimer.Interval = TimeSpan.FromMilliseconds(700);
        _rescanTimer.IsRepeating = false;
        _rescanTimer.Tick += (_, _) => _ = RescanLibraryAsync();
        try
        {
            _watcher = new FileSystemWatcher(App.Library.RootPath)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            };
            FileSystemEventHandler changed = (_, _) => dq.TryEnqueue(() => { _rescanTimer.Stop(); _rescanTimer.Start(); });
            _watcher.Created += changed;
            _watcher.Deleted += changed;
            _watcher.Changed += changed;
            _watcher.Renamed += (s, e) => changed(s, e);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            App.Log("Folder watcher unavailable: " + ex.Message);
        }
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) { _rescanTimer.Stop(); _rescanTimer.Start(); }
        };

        // Some sync drives (Google Drive's virtual drive, network folders) may not report changes to the watcher, so
        // also look every 30 seconds. A rescan only re-reads files whose modified time or size changed.
        _pollTimer = dq.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(30);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += (_, _) => _ = RescanLibraryAsync();
        _pollTimer.Start();
    }

    private bool _rescanning;

    private async Task RescanLibraryAsync()
    {
        if (_rescanning) { _rescanTimer?.Start(); return; } // look again after this one
        _rescanning = true;
        try
        {
            await _editor.SaveAsync(); // so the files on disk match what's on screen before we compare
            var store = App.Library.Store;
            TakeInRescan(await Task.Run(store.Rescan));
        }
        catch (Exception ex) { App.Log("Rescan failed: " + ex); }
        finally { _rescanning = false; }
    }

    private void TakeInRescan(bool changed)
    {
        // Something was typed while the folder was being read, perhaps a new title: it counts, not the file's older one.
        if (changed && _editor.IsDirty) _editor.Save();

        // The open page was changed outside Quill (a sync app brought in an edit from another PC) and has no unsaved
        // edits here: show the new version. (With unsaved edits, the save above kept the other version as its own page.)
        if (_editor.Page is { } current && !_editor.IsDirty && App.Library.Store.ChangedOnDisk(current.Id)
            && App.Library.Store.LoadPage(current.Id) is { } fresh)
            _editor.LoadPage(fresh);
        if (!changed) return;

        // The open page may have been renamed, moved or deleted outside Quill: follow it rather than undo it.
        if (_editor.Page is { } open)
        {
            var header = App.Library.Store.GetPageHeader(open.Id);
            if (header is null)
            {
                _editor.LoadPage(null);
                BuildTree();
                OpenFirstPage();
                return;
            }
            if (header.Title != open.Title || header.SectionId != open.SectionId)
            {
                open.Title = header.Title;
                open.SectionId = header.SectionId;
                _currentSectionId = header.SectionId;
                _editor.MarkDirty();
                _editor.Save();
                _editor.LoadPage(App.Library.Store.LoadPage(open.Id));
            }
        }
        BuildTree();
    }

    // =====================================================================================  updates

    private void SetUpUpdateCheck(Microsoft.UI.Dispatching.DispatcherQueue dq)
    {
        if (!UpdateChecker.CanCheck) return; // developer build (Visual Studio): nothing to update
        if (Environment.GetEnvironmentVariable("QUILL_UI_TEST") == "1") return; // UI tests: no update banner over the page
        string? downloadUrl = null;
        var release = UpdateChecker.ReleaseVersion is not null;
        var updateNow = new Button
        {
            Content = release ? "Download" : "Update and restart",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        updateNow.Click += async (_, _) =>
        {
            try
            {
                if (release)
                {
                    if (downloadUrl is not null) await Windows.System.Launcher.LaunchUriAsync(new Uri(downloadUrl));
                    return;
                }
                _editor.Save();
                UpdateChecker.StartUpdate();
                Close();
            }
            catch (Exception ex)
            {
                ShowMessage("Couldn't start the updater: " + ex.Message, InfoBarSeverity.Error);
            }
        };
        _updateBar.ActionButton = updateNow;
        var notes = new HyperlinkButton { Content = "See what's new" };

        async void Check()
        {
            var latest = await UpdateChecker.CheckAsync();
            if (latest is null) return;
            downloadUrl = latest.NotesUrl;
            notes.NavigateUri = new Uri(latest.NotesUrl);
            _updateBar.Message = release
                ? $"{latest.Title} is out. Download the installer and run it; your notes stay as they are."
                : $"{latest.Title} is ready.";
            _updateBar.IsOpen = true;
            if (notes.Parent is null) AddBeforeActionButton(_updateBar, notes);
        }

        _updateTimer = dq.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromHours(4);
        _updateTimer.IsRepeating = true;
        _updateTimer.Tick += (_, _) => Check();
        _updateTimer.Start();
        dq.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Check);
    }

    /// <summary>
    /// Puts a link on an InfoBar's own row, between the message and the action button. InfoBar has room for only one
    /// button there and shows Content on a second row, so the link goes straight into the panel that lays out the row.
    /// </summary>
    private static void AddBeforeActionButton(InfoBar bar, HyperlinkButton link)
    {
        bar.ApplyTemplate();
        if (FindRow(bar) is not { Children.Count: > 0 } row)
        {
            bar.Content = link; // a future WinUI with another template: second row rather than no link
            return;
        }
        var action = row.Children[^1];
        // The same spacing as the action button, in the one-row layout and in the stacked one for narrow windows.
        InfoBarPanel.SetHorizontalOrientationMargin(link, InfoBarPanel.GetHorizontalOrientationMargin(action));
        InfoBarPanel.SetVerticalOrientationMargin(link, InfoBarPanel.GetVerticalOrientationMargin(action));
        row.Children.Insert(row.Children.Count - 1, link);

        static InfoBarPanel? FindRow(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                if ((child as InfoBarPanel ?? FindRow(child)) is { } found) return found;
            }
            return null;
        }
    }

    // =====================================================================================  search

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (string.IsNullOrWhiteSpace(sender.Text)) { sender.ItemsSource = null; return; }
        _editor.Save();
        var hits = App.Library.Store.Search(sender.Text, 30).Select(r => new SearchHit(r)).ToList();
        sender.ItemsSource = hits.Count > 0 ? hits : new List<string> { "No matches" };
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var hit = args.ChosenSuggestion as SearchHit
                  ?? App.Library.Store.Search(args.QueryText, 1).Select(r => new SearchHit(r)).FirstOrDefault();
        if (hit is null) return;
        OpenPage(hit.Result.PageId);
        ShowView(View.Editor, animate: _view != View.Editor);
        sender.Text = "";
        sender.ItemsSource = null;
    }

    // =====================================================================================  import / export

    private async Task ImportMarkdownAsync()
    {
        var files = await _dialogs.PickOpenFilesAsync(true, ".md", ".markdown", ".txt");
        if (files.Count == 0) return;
        var section = EnsureSection();
        var importer = new MarkdownImporter(App.Library);
        Page? last = null;
        foreach (var f in files)
        {
            try { last = importer.ImportFile(f, section); }
            catch (Exception ex) { ShowMessage($"Couldn't import {Path.GetFileName(f)}: {ex.Message}", InfoBarSeverity.Error); }
        }
        BuildTree();
        if (last is not null) { OpenPage(last.Id); ShowView(View.Editor); }
        ShowMessage($"Imported {files.Count} file(s).");
    }

    private async Task ImportPdfAsync()
    {
        var files = await _dialogs.PickOpenFilesAsync(false, ".pdf");
        if (files.Count == 0) return;
        IReadOnlyList<uint>? pages;
        try { pages = await PdfPagePicker.PickAsync(files[0], Content.XamlRoot); }
        catch (Exception ex)
        {
            ShowMessage("Couldn't open that PDF: " + ex.Message, InfoBarSeverity.Error);
            return;
        }
        if (pages is null || pages.Count == 0) return;
        var section = EnsureSection();
        try
        {
            ShowMessage("Importing PDF…", InfoBarSeverity.Informational);
            var page = await PdfImporter.ImportAsync(files[0], section, pages);
            BuildTree();
            OpenPage(page.Id);
            ShowView(View.Editor);
            ShowMessage($"Imported {page.Blocks.Count} PDF page(s). Write on them with your pen.");
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't import that PDF: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task ExportPdfAsync(NavItem item)
    {
        _editor.SaveInkLayout();
        var file = await _dialogs.PickSaveFileAsync(MarkdownExporter.SafeFileName(item.DisplayTitle), "PDF document", ".pdf");
        if (file is null) return;
        try
        {
            var store = App.Library.Store;
            var exporter = new PdfExporter(App.Library);
            await Task.Run(() =>
            {
                switch (item.Kind)
                {
                    case NavKind.Notebook: exporter.ExportNotebook(store.GetNotebook(item.Id)!, file); break;
                    case NavKind.Section: exporter.ExportSection(store.GetSection(item.Id)!, file); break;
                    default: exporter.ExportPage(store.LoadPage(item.Id)!, file); break;
                }
            });
            ShowMessage($"Saved {Path.GetFileName(file)}.");
            // UI tests (QUILL_UI_TEST=1) check the file instead: a PDF viewer opening would take the focus.
            if (Environment.GetEnvironmentVariable("QUILL_UI_TEST") != "1")
                Process.Start(new ProcessStartInfo { FileName = file, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log("PDF export failed: " + ex);
            ShowMessage("PDF export failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private const string MdSingleFileSetting = "export.markdown.singleFile";
    private const string MdZipSetting = "export.markdown.zip";

    private async Task ExportMarkdownAsync(NavItem item)
    {
        _editor.SaveInkLayout();
        var store = App.Library.Store;
        var inkOverText = false;
        try
        {
            var check = new MarkdownExporter(App.Library);
            inkOverText = await Task.Run(() => item.Kind switch
            {
                NavKind.Notebook => store.GetNotebook(item.Id) is { } notebook && check.HasInkOverText(notebook),
                NavKind.Section => store.GetSection(item.Id) is { } section && check.HasInkOverText(section),
                _ => store.LoadPage(item.Id) is { } page && MarkdownExporter.HasInkOverText(page),
            });
        }
        catch (Exception ex) { App.Log("Couldn't check for writing over text: " + ex); }
        var choice = await AskMarkdownOptionsAsync(store.GetSetting(MdSingleFileSetting) == "1", store.GetSetting(MdZipSetting) == "1", inkOverText);
        if (choice is not { } opts) return;
        store.SetSetting(MdSingleFileSetting, opts.SingleFile ? "1" : "0");
        store.SetSetting(MdZipSetting, opts.Zip ? "1" : "0");

        var folder = await _dialogs.PickFolderAsync();
        if (folder is null) return;
        try
        {
            var exporter = new MarkdownExporter(App.Library, new MarkdownExportOptions
            {
                Images = opts.SingleFile ? MarkdownImageMode.Embedded : MarkdownImageMode.Folder,
                RenderInkPng = InkImage.RenderPngForExport,
            });
            string Export(string dir) => item.Kind switch
            {
                NavKind.Notebook => exporter.ExportNotebook(store.GetNotebook(item.Id)!, dir),
                NavKind.Section => exporter.ExportSection(store.GetSection(item.Id)!, dir),
                _ => exporter.ExportPage(store.LoadPage(item.Id)!, dir),
            };
            var result = await Task.Run(() => opts.Zip && !opts.SingleFile
                ? MarkdownExporter.ExportZip(folder, item.DisplayTitle, dir => Export(dir))
                : Export(folder));
            ShowMessage($"Exported to {result}.");
        }
        catch (Exception ex)
        {
            App.Log("Markdown export failed: " + ex);
            ShowMessage("Markdown export failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>
    /// Asks how drawings and pictures should travel with the Markdown. Null if cancelled. <paramref name="inkOverText"/>
    /// adds a warning that writing over text becomes separate pictures.
    /// </summary>
    private async Task<(bool SingleFile, bool Zip)?> AskMarkdownOptionsAsync(bool singleFile, bool zip, bool inkOverText)
    {
        static TextBlock Note(string text) => new()
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextSecondary, FontSize = 12, Margin = new Thickness(28, -4, 0, 4),
        };

        var zipBox = new CheckBox { Content = "Save as a .zip", IsChecked = zip && !singleFile, IsEnabled = !singleFile };
        var singleBox = new CheckBox { Content = "Embed drawings in the .md", IsChecked = singleFile };
        singleBox.Checked += (_, _) => { zipBox.IsChecked = false; zipBox.IsEnabled = false; };
        singleBox.Unchecked += (_, _) => zipBox.IsEnabled = true;

        var panel = new StackPanel { Spacing = 6, MaxWidth = 440 };
        panel.Children.Add(new TextBlock
        {
            Text = "Drawings are saved in an images folder. Keep it next to the .md file.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        });
        if (inkOverText) panel.Children.Add(OrangeWarning("Drawings over text will be saved to the side, as separate pictures."));
        panel.Children.Add(zipBox);
        panel.Children.Add(Note("Text and images in one file."));
        panel.Children.Add(singleBox);
        panel.Children.Add(Note("No images folder, but a larger file. GitHub and some sites won't show them."));

        var dlg = new ContentDialog
        {
            Title = "Export as Markdown", Content = panel, PrimaryButtonText = "Export", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await _dialogs.ShowAsync(dlg) != ContentDialogResult.Primary) return null;
        return (singleBox.IsChecked == true, zipBox.IsChecked == true);
    }

    /// <summary>An orange callout with a warning sign. (InfoBar's own warning colour is yellow.)</summary>
    private static Border OrangeWarning(string text)
    {
        static SolidColorBrush Orange(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 0xF7, 0x63, 0x0C));
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new FontIcon { Glyph = "\uE7BA", FontSize = 16, Foreground = Orange(0xFF), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
        var message = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(message, 1);
        row.Children.Add(message);
        return new Border
        {
            Child = row, Background = Orange(0x2E), BorderBrush = Orange(0xB0), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8),
        };
    }

    // =====================================================================================  backups

    private async Task AutoBackupAsync()
    {
        if (_backupRunning || !App.Backups.IsBackupDue(DateTimeOffset.Now)) return;
        _backupRunning = true;
        try
        {
            _editor.Save();
            var info = await Task.Run(() => App.Backups.CreateBackup());
            if (info.Skipped.Count > 0) ShowMessage(BackedUpWithout(info), InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            App.Log("Auto backup failed: " + ex);
            ShowMessage("Automatic backup failed: " + ex.Message, InfoBarSeverity.Warning);
        }
        finally { _backupRunning = false; }
    }

    private static string BackedUpWithout(BackupInfo info) =>
        $"The backup is missing {info.Skipped.Count} file(s) that another app has open, e.g. {Path.GetFileName(info.Skipped[0])}. Older backups were kept.";

    private async Task BackupNowAsync()
    {
        if (_backupRunning) return;
        _backupRunning = true;
        try
        {
            _editor.Save();
            var info = await Task.Run(() => App.Backups.CreateBackup());
            if (info.Skipped.Count > 0) ShowMessage(BackedUpWithout(info), InfoBarSeverity.Warning);
            else ShowMessage($"Backed up to {info.Path}");
        }
        catch (Exception ex)
        {
            ShowMessage("Backup failed: " + ex.Message, InfoBarSeverity.Error);
        }
        finally { _backupRunning = false; }
    }

    private async Task RestoreAsync()
    {
        var backups = App.Backups.ListBackups();
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320, MinWidth = 420,
            ItemsSource = backups.Select(b => $"{b.CreatedAt.LocalDateTime:ddd d MMM yyyy, h:mm tt}   ({b.SizeBytes / 1024.0 / 1024.0:0.0} MB)").ToList(),
        };
        if (backups.Count > 0) list.SelectedIndex = 0;
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = backups.Count > 0 ? $"Backups in {App.Backups.BackupFolder}:" : $"No backups found in {App.Backups.BackupFolder}.",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(list);
        panel.Children.Add(new TextBlock
        {
            Text = "Restoring replaces everything in Quill with the backup. Your current notes are backed up first, so you can undo it.",
            TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextSecondary, MaxWidth = 420,
        });
        var dlg = new ContentDialog
        {
            Title = "Restore from backup", Content = panel,
            PrimaryButtonText = "Restore selected", SecondaryButtonText = "Choose a file…", CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = backups.Count > 0,
        };
        var result = await _dialogs.ShowAsync(dlg);
        string? path = null;
        if (result == ContentDialogResult.Primary && list.SelectedIndex >= 0) path = backups[list.SelectedIndex].Path;
        else if (result == ContentDialogResult.Secondary) path = (await _dialogs.PickOpenFilesAsync(false, ".zip")).FirstOrDefault();
        if (path is null) return;

        try
        {
            _editor.Save();
            _editor.LoadPage(null);
            var safety = await Task.Run(() => App.Backups.Restore(path));
            _currentSectionId = null;
            BuildTree();
            OpenFirstPage();
            ShowMessage($"Restored. Your previous notes were saved to {safety.Path}.");
        }
        catch (Exception ex)
        {
            App.Log("Restore failed: " + ex);
            BuildTree();
            OpenFirstPage();
            ShowMessage("Restore failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Settings > Notes folder: where the notes are, with Open and Change buttons.</summary>
    private FrameworkElement NotesFolderCard()
    {
        var open = new Button { Content = "Open" };
        open.Click += (_, _) => OpenPath(App.Library.RootPath);
        var change = new Button { Content = "Change…", IsEnabled = App.CanChangeNotesFolder };
        change.Click += async (_, _) => await ChangeNotesFolderAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, change } };
        var note = App.CanChangeNotesFolder ? "" : "\nSet by QUILL_DATA."; // why Change is greyed out
        return SettingsView.Card("Change notes folder", App.Library.RootPath + note, buttons, "\uE8B7");
    }

    /// <summary>
    /// Settings > Change notes folder: pick a folder (e.g. in Google Drive), then either move the notes there or, if it
    /// already holds Quill notes (synced from another PC), switch to those. Quill restarts to open the new folder.
    /// The old folder is never deleted.
    /// </summary>
    private async Task ChangeNotesFolderAsync()
    {
        var picked = await _dialogs.PickFolderAsync();
        if (picked is null) return;
        var current = App.Library.RootPath;
        var target = NotesFolder.TargetFor(picked);
        if (NotesFolder.Problem(current, App.Library.DataPath, target) is { } problem)
        {
            ShowMessage(problem, InfoBarSeverity.Warning);
            return;
        }

        if (NotesFolder.HasNotes(target))
        {
            if (!await _dialogs.ConfirmAsync("Use the notes in this folder?",
                    $"{target} already has Quill notes in it, for example from another PC. Quill will restart and open them.\n\n" +
                    $"Your current notes stay where they are, in {current}.", "Switch and restart"))
                return;
        }
        else
        {
            if (!await _dialogs.ConfirmAsync("Move your notes?",
                    $"Quill will copy your notebooks, pages and pictures to {target} and restart.\n\n" +
                    $"Your current folder, {current}, is left as it is. Delete it yourself once you've checked everything is there.",
                    "Move and restart"))
                return;
            _editor.CancelPageResize();
            _editor.Save();
            _editor.FlushPreview();
            try
            {
                var copied = await Task.Run(() => NotesFolder.CopyLibrary(current, target));
                App.Log($"Copied {copied} file(s) from {current} to {target}");
            }
            catch (Exception ex)
            {
                App.Log("Moving notes failed: " + ex);
                ShowMessage("Couldn't copy your notes there: " + ex.Message + " Nothing was changed; your notes are still in " + current + ".",
                    InfoBarSeverity.Error);
                return;
            }
        }

        try { NotesFolder.WriteOverride(Library.DefaultDataPath, target, Library.DefaultRoot); }
        catch (Exception ex)
        {
            ShowMessage("Couldn't save the new notes folder: " + ex.Message, InfoBarSeverity.Error);
            return;
        }
        _restartOnClose = true;
        Close();
    }

    private async Task BackupSettingsAsync()
    {
        var svc = App.Backups;
        var folderText = new TextBlock { Text = svc.BackupFolder, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
        var browse = new Button { Content = "Change folder…" };
        string folder = svc.BackupFolder;
        browse.Click += async (_, _) =>
        {
            var f = await _dialogs.PickFolderAsync();
            if (f is not null) { folder = f; folderText.Text = f; }
        };
        var intervals = new (string Name, int Hours)[] { ("Off", 0), ("Every hour", 1), ("Every 6 hours", 6), ("Daily", 24), ("Weekly", 168) };
        var interval = new ComboBox { ItemsSource = intervals.Select(i => i.Name).ToList(), Header = "Automatic backups", MinWidth = 200 };
        interval.SelectedIndex = Math.Max(0, Array.FindIndex(intervals, i => i.Hours == svc.IntervalHours));
        var keep = new NumberBox { Header = "Backups to keep", Value = svc.KeepCount, Minimum = 1, Maximum = 365, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var last = new TextBlock
        {
            Text = svc.LastBackup is { } d ? $"Last backup: {d.LocalDateTime:ddd d MMM, h:mm tt}" : "No backups yet.",
            Foreground = Palette.TextSecondary,
        };
        var panel = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Backup folder", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                folderText, browse, interval, keep, last,
                new TextBlock
                {
                    Text = "Tip: pick a folder inside OneDrive or Dropbox to keep an off-device copy.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextSecondary, MaxWidth = 380,
                },
            },
        };
        var dlg = new ContentDialog { Title = "Backup settings", Content = panel, PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
        if (await _dialogs.ShowAsync(dlg) != ContentDialogResult.Primary) return;
        svc.BackupFolder = folder;
        svc.IntervalHours = intervals[Math.Max(0, interval.SelectedIndex)].Hours;
        if (!double.IsNaN(keep.Value)) svc.KeepCount = (int)keep.Value;
        ShowMessage("Backup settings saved.");
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(nint process, uint exitCode);
}
