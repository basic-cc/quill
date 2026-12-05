using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Quill.App.Editor;
using Quill.App.Ink;
using Quill.App.Services;
using Quill.Core.Backup;
using Quill.Core.Export;
using Quill.Core.Import;
using Quill.Core.Model;

namespace Quill.App;

public enum NavKind { Notebook, Section, Page }

/// <summary>A node in the sidebar tree. The tree shows <see cref="ToString"/>.</summary>
public sealed record NavItem(NavKind Kind, string Id, string Title)
{
    public override string ToString() => Kind switch
    {
        NavKind.Notebook => "📓  " + Title,
        NavKind.Section => "📁  " + Title,
        _ => string.IsNullOrWhiteSpace(Title) ? "Untitled page" : Title,
    };
}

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
    private readonly TreeView _tree = new() { SelectionMode = TreeViewSelectionMode.Single, CanDragItems = false, CanReorderItems = false };
    private readonly Dictionary<string, TreeViewNode> _nodes = new();
    private readonly HashSet<string> _collapsed = new();
    private readonly AutoSuggestBox _search;
    private readonly InfoBar _info = new() { IsClosable = true, Margin = new Thickness(12, 8, 12, 0) };
    private readonly InfoBar _updateBar = new() { IsClosable = true, Margin = new Thickness(12, 8, 12, 0), Severity = InfoBarSeverity.Informational, Title = "Update available" };
    private DispatcherQueueTimer? _updateTimer;
    private readonly PageEditor _editor;
    private readonly Dialogs _dialogs;
    private readonly DispatcherQueueTimer _backupTimer;
    private readonly DispatcherQueueTimer _infoTimer;
    private string? _currentSectionId;
    private bool _backupRunning;
    private FileSystemWatcher? _watcher;
    private DispatcherQueueTimer? _rescanTimer;

    public MainWindow()
    {
        Title = "Quill";
        SystemBackdrop = new MicaBackdrop();
        _dialogs = new Dialogs(this);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1500, 980));

        _editor = new PageEditor(new InkToolState(App.Library.Store));
        _editor.TitleChanged += p => UpdateNode(p.Id, NavKind.Page, p.Title);
        _editor.Message += ShowMessage;

        // ---------------- sidebar
        _search = new AutoSuggestBox
        {
            PlaceholderText = "Search notes and handwriting",
            QueryIcon = new SymbolIcon(Symbol.Find),
            Margin = new Thickness(12, 8, 12, 8),
        };
        _search.TextChanged += OnSearchTextChanged;
        _search.QuerySubmitted += OnSearchSubmitted;

        _tree.ItemInvoked += OnTreeItemInvoked;
        _tree.Expanding += (_, e) => { if (e.Node.Content is NavItem n) _collapsed.Remove(n.Id); };
        _tree.Collapsed += (_, e) => { if (e.Node.Content is NavItem n) _collapsed.Add(n.Id); };
        _tree.ContextRequested += OnTreeContextRequested;

        var newPage = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "", FontSize = 14 }, new TextBlock { Text = "New page" } } },
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        newPage.Click += async (_, _) => await NewPageAsync();

        var newMenu = new MenuFlyout();
        AddItem(newMenu, "New notebook", "", async () => await NewNotebookAsync());
        AddItem(newMenu, "New section", "", async () => await NewSectionAsync(null));
        var newButton = new DropDownButton { Content = new FontIcon { Glyph = "", FontSize = 14 }, Flyout = newMenu };
        ToolTipService.SetToolTip(newButton, "New notebook or section");

        var libraryButton = new DropDownButton { Content = new FontIcon { Glyph = "", FontSize = 14 }, Flyout = BuildLibraryMenu() };
        ToolTipService.SetToolTip(libraryButton, "Import, export and backups");

        var commands = new Grid { Margin = new Thickness(12, 8, 12, 12), ColumnSpacing = 6 };
        commands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        commands.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        commands.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        commands.Children.Add(newPage);
        commands.Children.Add(newButton); Grid.SetColumn(newButton, 1);
        commands.Children.Add(libraryButton); Grid.SetColumn(libraryButton, 2);

        var appTitle = new TextBlock
        {
            Text = "Quill", Margin = new Thickness(16, 14, 12, 0),
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
        };

        var sidebar = new Grid
        {
            Background = (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.Children.Add(appTitle);
        sidebar.Children.Add(_search); Grid.SetRow(_search, 1);
        var treeScroll = new ScrollViewer { Content = _tree, Padding = new Thickness(4, 0, 4, 0) };
        sidebar.Children.Add(treeScroll); Grid.SetRow(treeScroll, 2);
        sidebar.Children.Add(commands); Grid.SetRow(commands, 3);

        // ---------------- content
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var bars = new StackPanel { Children = { _updateBar, _info } };
        content.Children.Add(bars);
        content.Children.Add(_editor); Grid.SetRow(_editor, 1);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(sidebar);
        root.Children.Add(content); Grid.SetColumn(content, 1);
        Content = root;

        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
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
            _watcher?.Dispose();
            _editor.Save();
            App.Library.Dispose();
        };

        SeedIfEmpty();
        BuildTree();
        OpenFirstPage();
        WatchLibraryFolder(dq);

        if (App.Library.Migration is { } m)
            ShowMessage($"Your notes are now regular folders and files in {App.Library.RootPath}, so you can see them in File Explorer. " +
                        $"Moved {m.Pages} page(s); the old database is kept at {m.OldDatabaseKeptAt}.", InfoBarSeverity.Informational);
        if (App.Library.Store.UnreadableFiles.Count > 0)
            ShowMessage($"Couldn't read {App.Library.Store.UnreadableFiles.Count} page file(s), e.g. {App.Library.Store.UnreadableFiles[0]}. They were left as they are.", InfoBarSeverity.Warning);
    }

    // =====================================================================================  library folder

    /// <summary>Picks up notebooks, folders and pages that were added, renamed, moved or deleted in File Explorer.</summary>
    private void WatchLibraryFolder(Microsoft.UI.Dispatching.DispatcherQueue dq)
    {
        _rescanTimer = dq.CreateTimer();
        _rescanTimer.Interval = TimeSpan.FromMilliseconds(700);
        _rescanTimer.IsRepeating = false;
        _rescanTimer.Tick += (_, _) => RescanLibrary();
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
    }

    private void RescanLibrary()
    {
        bool changed;
        try { changed = App.Library.Store.Rescan(); }
        catch (Exception ex) { App.Log("Rescan failed: " + ex); return; }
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

    private void OpenLocation(NavItem item)
    {
        _editor.Save();
        var path = App.Library.Store.GetPath(item.Id);
        try
        {
            if (path is null) throw new FileNotFoundException();
            ShellFiles.OpenLocation(path);
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't open the file location: " + ex.Message, InfoBarSeverity.Error);
        }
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

    private static void AddItem(MenuFlyout menu, string text, string glyph, Action action)
    {
        var it = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        it.Click += (_, _) => action();
        menu.Items.Add(it);
    }

    // =====================================================================================  updates

    private void SetUpUpdateCheck(Microsoft.UI.Dispatching.DispatcherQueue dq)
    {
        if (UpdateChecker.InstalledVersion is null) return; // developer build (Visual Studio): nothing to update
        var updateNow = new Button { Content = "Update and restart", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        updateNow.Click += (_, _) =>
        {
            try
            {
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

        async void Check()
        {
            var latest = await UpdateChecker.CheckAsync();
            if (latest is null) return;
            _updateBar.Message = $"A newer build of Quill is ready: {latest.Title}";
            _updateBar.IsOpen = true;
        }

        _updateTimer = dq.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromHours(4);
        _updateTimer.IsRepeating = true;
        _updateTimer.Tick += (_, _) => Check();
        _updateTimer.Start();
        dq.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Check);
    }

    // =====================================================================================  tree

    private void SeedIfEmpty()
    {
        var store = App.Library.Store;
        if (store.GetNotebooks().Count > 0) return;
        var nb = store.CreateNotebook("My Notebook");
        var sec = store.CreateSection(nb.Id, "Quick Notes");
        var page = store.CreatePage(sec.Id, "Welcome to Quill");
        page.Blocks.Clear();
        void Add(BlockType t, string text) => page.Blocks.Add(new Block { PageId = page.Id, Type = t, Text = text });
        Add(BlockType.Paragraph, "Type anywhere to write text. Pick up your pen to write by hand: it opens a drawing area right where you write.");
        Add(BlockType.Heading2, "Shortcuts");
        Add(BlockType.Bullet, "Start a line with # , ## or ### for headings, - for bullets, 1. for numbers, [] for a checklist, > for a quote, ``` for code, --- for a divider.");
        Add(BlockType.Bullet, "Flip the pen to erase. Hold the pen button to lasso, then choose Convert to text.");
        Add(BlockType.Bullet, "Turn on More (…) > Write over text to annotate on top of typed text.");
        Add(BlockType.Bullet, "Use the … menu at the bottom left to export to PDF or Markdown, import Markdown or PDFs, and manage backups.");
        Add(BlockType.Checklist, "Try ticking this box");
        page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Ink, Height = 260 });
        store.SavePage(page);
    }

    private void BuildTree()
    {
        var store = App.Library.Store;
        var selectedId = (_tree.SelectedNode?.Content as NavItem)?.Id;
        _tree.RootNodes.Clear();
        _nodes.Clear();
        foreach (var nb in store.GetNotebooks())
        {
            var nbNode = Node(new NavItem(NavKind.Notebook, nb.Id, nb.Title));
            _tree.RootNodes.Add(nbNode);
            foreach (var s in store.GetSections(nb.Id))
            {
                var sNode = Node(new NavItem(NavKind.Section, s.Id, s.Title));
                nbNode.Children.Add(sNode);
                foreach (var p in store.GetPages(s.Id))
                    sNode.Children.Add(Node(new NavItem(NavKind.Page, p.Id, p.Title)));
            }
        }
        if (selectedId is not null && _nodes.TryGetValue(selectedId, out var sel)) _tree.SelectedNode = sel;
    }

    private TreeViewNode Node(NavItem item)
    {
        var n = new TreeViewNode { Content = item, IsExpanded = item.Kind != NavKind.Page && !_collapsed.Contains(item.Id) };
        _nodes[item.Id] = n;
        return n;
    }

    private void UpdateNode(string id, NavKind kind, string title)
    {
        if (_nodes.TryGetValue(id, out var node)) node.Content = new NavItem(kind, id, title);
    }

    private void SelectNode(string id)
    {
        if (!_nodes.TryGetValue(id, out var node)) return;
        for (var p = node.Parent; p is not null; p = p.Parent) p.IsExpanded = true;
        _tree.SelectedNode = node;
    }

    private void OnTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        var node = args.InvokedItem as TreeViewNode ?? _tree.SelectedNode;
        if (node?.Content is not NavItem item) return;
        switch (item.Kind)
        {
            case NavKind.Page:
                OpenPage(item.Id);
                break;
            case NavKind.Section:
                _currentSectionId = item.Id;
                node.IsExpanded = !node.IsExpanded;
                break;
            default:
                node.IsExpanded = !node.IsExpanded;
                break;
        }
    }

    private void OpenPage(string id)
    {
        if (_editor.Page?.Id == id) return;
        _editor.Save();
        var page = App.Library.Store.LoadPage(id);
        if (page is null) return;
        _currentSectionId = page.SectionId;
        _editor.LoadPage(page);
        SelectNode(id);
        App.Library.Store.SetSetting("lastPage", id);
    }

    private void OpenFirstPage()
    {
        var store = App.Library.Store;
        var last = store.GetSetting("lastPage");
        if (last is not null && store.LoadPage(last) is not null) { OpenPage(last); return; }
        foreach (var nb in store.GetNotebooks())
            foreach (var s in store.GetSections(nb.Id))
                foreach (var p in store.GetPages(s.Id))
                {
                    OpenPage(p.Id);
                    return;
                }
        _editor.LoadPage(null);
    }

    private void OnTreeContextRequested(UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e)
    {
        DependencyObject? el = e.OriginalSource as DependencyObject;
        while (el is not null and not TreeViewItem) el = VisualTreeHelper.GetParent(el);
        if (el is not TreeViewItem container) return;
        var node = _tree.NodeFromContainer(container);
        if (node?.Content is not NavItem item) return;

        var menu = new MenuFlyout();
        switch (item.Kind)
        {
            case NavKind.Notebook:
                AddItem(menu, "New section", "", async () => await NewSectionAsync(item.Id));
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "\uE8DA", () => OpenLocation(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Export notebook as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export notebook as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete notebook", "", async () => await DeleteAsync(item));
                break;
            case NavKind.Section:
                AddItem(menu, "New page", "", async () => { _currentSectionId = item.Id; await NewPageAsync(); });
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "\uE8DA", () => OpenLocation(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Import Markdown here…", "", async () => { _currentSectionId = item.Id; await ImportMarkdownAsync(); });
                AddItem(menu, "Import PDF here…", "", async () => { _currentSectionId = item.Id; await ImportPdfAsync(); });
                AddItem(menu, "Export section as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export section as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete section", "", async () => await DeleteAsync(item));
                break;
            default:
                AddItem(menu, "Rename", "", async () => await RenameAsync(item));
                AddItem(menu, "Open file location", "\uE8DA", () => OpenLocation(item));
                AddItem(menu, "Export page as PDF…", "", async () => await ExportPdfAsync(item));
                AddItem(menu, "Export page as Markdown…", "", async () => await ExportMarkdownAsync(item));
                menu.Items.Add(new MenuFlyoutSeparator());
                AddItem(menu, "Delete page", "", async () => await DeleteAsync(item));
                break;
        }
        if (e.TryGetPosition(container, out var pt)) menu.ShowAt(container, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = pt });
        else menu.ShowAt(container);
        e.Handled = true;
    }

    // =====================================================================================  create / rename / delete

    private string EnsureSection()
    {
        var store = App.Library.Store;
        if (_currentSectionId is not null && store.GetSection(_currentSectionId) is not null) return _currentSectionId;
        var nb = store.GetNotebooks().FirstOrDefault() ?? store.CreateNotebook("My Notebook");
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
        await NewPageAsync();
    }

    private async Task NewSectionAsync(string? notebookId)
    {
        var store = App.Library.Store;
        notebookId ??= _currentSectionId is not null ? store.GetSection(_currentSectionId)?.NotebookId : null;
        notebookId ??= (store.GetNotebooks().FirstOrDefault() ?? store.CreateNotebook("My Notebook")).Id;
        var name = await _dialogs.PromptAsync("New section", "", "Create", "Section name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var sec = store.CreateSection(notebookId, name);
        _currentSectionId = sec.Id;
        await NewPageAsync();
    }

    private async Task RenameAsync(NavItem item)
    {
        var name = await _dialogs.PromptAsync("Rename", item.Title, "Rename");
        if (name is null) return;
        var store = App.Library.Store;
        switch (item.Kind)
        {
            case NavKind.Notebook:
                var nb = store.GetNotebooks().First(n => n.Id == item.Id);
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
                else if (store.LoadPage(item.Id) is { } p)
                {
                    p.Title = name;
                    store.SavePageHeader(p);
                }
                break;
        }
        UpdateNode(item.Id, item.Kind, name);
    }

    private async Task DeleteAsync(NavItem item)
    {
        var what = item.Kind switch
        {
            NavKind.Notebook => "this notebook and all its sections and pages",
            NavKind.Section => "this section and all its pages",
            _ => "this page",
        };
        if (!await _dialogs.ConfirmAsync($"Delete \"{item}\"?", $"This moves {what} to the Recycle Bin.", "Delete"))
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
        BuildTree();
        if (affectsOpen) OpenFirstPage();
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
        sender.Text = "";
        sender.ItemsSource = null;
    }

    // =====================================================================================  import / export

    private MenuFlyout BuildLibraryMenu()
    {
        var menu = new MenuFlyout();
        AddItem(menu, "Import Markdown…", "", async () => await ImportMarkdownAsync());
        AddItem(menu, "Import PDF to annotate…", "", async () => await ImportPdfAsync());
        AddItem(menu, "Insert image on this page…", "", async () => await InsertImageAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddItem(menu, "Export this page as PDF…", "", async () => { if (_editor.Page is { } p) await ExportPdfAsync(new NavItem(NavKind.Page, p.Id, p.DisplayTitle)); });
        AddItem(menu, "Export this page as Markdown…", "", async () => { if (_editor.Page is { } p) await ExportMarkdownAsync(new NavItem(NavKind.Page, p.Id, p.DisplayTitle)); });
        menu.Items.Add(new MenuFlyoutSeparator());
        AddItem(menu, "Back up now", "", async () => await BackupNowAsync());
        AddItem(menu, "Restore from backup…", "", async () => await RestoreAsync());
        AddItem(menu, "Backup settings…", "", async () => await BackupSettingsAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddItem(menu, "Open notes folder", "", () => ShellFiles.OpenLocation(App.Library.RootPath));
        return menu;
    }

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
        if (last is not null) OpenPage(last.Id);
        ShowMessage($"Imported {files.Count} file(s).");
    }

    private async Task ImportPdfAsync()
    {
        var files = await _dialogs.PickOpenFilesAsync(false, ".pdf");
        if (files.Count == 0) return;
        var section = EnsureSection();
        try
        {
            ShowMessage("Importing PDF…", InfoBarSeverity.Informational);
            var page = await PdfImporter.ImportAsync(files[0], section);
            BuildTree();
            OpenPage(page.Id);
            ShowMessage($"Imported {page.Blocks.Count} PDF page(s). Write on them with your pen.");
        }
        catch (Exception ex)
        {
            ShowMessage("Couldn't import that PDF: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task InsertImageAsync()
    {
        if (_editor.Page is null) return;
        var files = await _dialogs.PickOpenFilesAsync(false, ".png", ".jpg", ".jpeg", ".gif", ".bmp");
        if (files.Count == 0) return;
        await _editor.InsertImageFileAsync(files[0]);
    }

    private async Task ExportPdfAsync(NavItem item)
    {
        _editor.Save();
        var file = await _dialogs.PickSaveFileAsync(MarkdownExporter.SafeFileName(item.Title), "PDF document", ".pdf");
        if (file is null) return;
        try
        {
            var store = App.Library.Store;
            var exporter = new PdfExporter(App.Library);
            await Task.Run(() =>
            {
                switch (item.Kind)
                {
                    case NavKind.Notebook: exporter.ExportNotebook(store.GetNotebooks().First(n => n.Id == item.Id), file); break;
                    case NavKind.Section: exporter.ExportSection(store.GetSection(item.Id)!, file); break;
                    default: exporter.ExportPage(store.LoadPage(item.Id)!, file); break;
                }
            });
            ShowMessage($"Saved {Path.GetFileName(file)}.");
            Process.Start(new ProcessStartInfo { FileName = file, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log("PDF export failed: " + ex);
            ShowMessage("PDF export failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task ExportMarkdownAsync(NavItem item)
    {
        _editor.Save();
        var folder = await _dialogs.PickFolderAsync();
        if (folder is null) return;
        try
        {
            var store = App.Library.Store;
            var exporter = new MarkdownExporter(App.Library);
            var result = await Task.Run(() => item.Kind switch
            {
                NavKind.Notebook => exporter.ExportNotebook(store.GetNotebooks().First(n => n.Id == item.Id), folder),
                NavKind.Section => exporter.ExportSection(store.GetSection(item.Id)!, folder),
                _ => exporter.ExportPage(store.LoadPage(item.Id)!, folder),
            });
            ShowMessage($"Exported to {result}.");
        }
        catch (Exception ex)
        {
            App.Log("Markdown export failed: " + ex);
            ShowMessage("Markdown export failed: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    // =====================================================================================  backups

    private async Task AutoBackupAsync()
    {
        if (_backupRunning || !App.Backups.IsBackupDue(DateTimeOffset.Now)) return;
        _backupRunning = true;
        try
        {
            _editor.Save();
            await Task.Run(() => App.Backups.CreateBackup());
        }
        catch (Exception ex)
        {
            App.Log("Auto backup failed: " + ex);
            ShowMessage("Automatic backup failed: " + ex.Message, InfoBarSeverity.Warning);
        }
        finally { _backupRunning = false; }
    }

    private async Task BackupNowAsync()
    {
        if (_backupRunning) return;
        _backupRunning = true;
        try
        {
            _editor.Save();
            var info = await Task.Run(() => App.Backups.CreateBackup());
            ShowMessage($"Backed up to {info.Path}");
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
            TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = 420,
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
            Opacity = 0.7,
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
                    TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = 380,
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
}
