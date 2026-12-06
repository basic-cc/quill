using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Quill.App.Services;
using Quill.Core.Home;
using Quill.Core.Storage;
using Windows.ApplicationModel.DataTransfer;

namespace Quill.App.Home;

/// <summary>
/// The Home page: a board of widgets (statistics, recent notes, changelog, feedback) that you can drag into any order.
/// The order is saved in settings under <see cref="LayoutSetting"/>.
/// </summary>
public sealed class HomeView : Grid
{
    public const string LayoutSetting = "home.widgets";
    private const string StatsKey = "stats", RecentKey = "recent", UpdatesKey = "updates";
    private static readonly string[] DefaultOrder = { StatsKey, RecentKey, UpdatesKey };

    /// <summary>Changelog and Submit feedback used to be separate widgets; a saved layout puts the combined one where the first of them was.</summary>
    private static readonly Dictionary<string, string> RenamedKeys = new() { ["changelog"] = UpdatesKey, ["feedback"] = UpdatesKey };
    private const int RecentCount = 7;

    private readonly NotebookStore _store;
    private readonly WidgetBoard _board = new();
    private readonly TextBlock _greeting = new() { Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] };
    private readonly TextBlock _date = new() { FontSize = 13 };

    // statistics
    private readonly TextBlock _inkValue = new() { FontSize = 40, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, LineHeight = 46 };
    private readonly TextBlock _inkCaption = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<string, TextBlock> _statValues = new();
    private int _statsVersion;

    // recent notes
    private readonly StackPanel _recent = new() { Spacing = 2 };

    public event Action<string>? PageOpened;
    public event Action<string, InfoBarSeverity>? Message;

    public HomeView(NotebookStore store)
    {
        _store = store;
        Background = Palette.Get("LayerFillColorDefaultBrush");
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _greeting.Foreground = Palette.TextPrimary;
        _date.Foreground = Palette.TextSecondary;
        var header = new StackPanel { Padding = new Thickness(32, 20, 32, 8), Spacing = 2 };
        header.Children.Add(_greeting);
        header.Children.Add(_date);
        Children.Add(header);

        _board.Margin = new Thickness(32, 8, 32, 40);
        _board.Add(Wrap(StatsKey, "Statistics", "", BuildStats, w => w.AddAction("", "Recount", RefreshStats)));
        _board.Add(Wrap(RecentKey, "Recent notes", "", BuildRecent));
        _board.Add(Wrap(UpdatesKey, "Changelog and feedback", "\uE946", BuildUpdates));
        _board.SetOrder(WidgetLayout.Resolve(_store.GetSetting(LayoutSetting), DefaultOrder, RenamedKeys));
        _board.OrderChanged += () => _store.SetSetting(LayoutSetting, WidgetLayout.Serialize(_board.Order));

        var scroll = new ScrollViewer { Content = _board };
        SetRow(scroll, 1);
        Children.Add(scroll);
    }

    /// <summary>Re-reads recent notes and recounts statistics. Call when the page is shown.</summary>
    public void Refresh()
    {
        var now = DateTime.Now;
        _greeting.Text = now.Hour switch { < 5 => "Good evening", < 12 => "Good morning", < 18 => "Good afternoon", _ => "Good evening" };
        _date.Text = now.ToString("dddd d MMMM");
        RefreshRecent();
        RefreshStats();
    }

    /// <summary>Puts every widget back in its first place.</summary>
    public void ResetLayout()
    {
        _board.SetOrder(DefaultOrder);
        _store.SetSetting(LayoutSetting, WidgetLayout.Serialize(DefaultOrder));
    }

    private HomeWidget Wrap(string key, string title, string glyph, Func<FrameworkElement> build, Action<HomeWidget>? decorate = null)
    {
        var w = new HomeWidget(key, title, glyph);
        w.ShiftRequested = d => _board.Shift(w, d);
        w.CanShift = d => _board.CanShift(w, d);
        w.ResetRequested = ResetLayout;
        try
        {
            w.Body = build();
            decorate?.Invoke(w);
        }
        catch (Exception ex)
        {
            // Keep Quill running, but log it as unhandled so the CI launch test still fails on a broken widget.
            App.Log($"Unhandled: building the {title} widget failed: {ex}");
            w.Body = Muted("Couldn't show this widget: " + ex.Message);
        }
        return w;
    }

    // =====================================================================  statistics

    private FrameworkElement BuildStats()
    {
        var panel = new StackPanel { Spacing = 14 };

        _inkValue.Foreground = Palette.Get("AccentTextFillColorPrimaryBrush");
        _inkCaption.Foreground = Palette.TextSecondary;
        var hero = new StackPanel { Spacing = 0 };
        hero.Children.Add(new TextBlock { Text = "Ink written with your pen", FontSize = 13, Foreground = Palette.TextSecondary });
        hero.Children.Add(_inkValue);
        hero.Children.Add(_inkCaption);
        panel.Children.Add(hero);

        var tiles = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (int i = 0; i < 3; i++) tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 2; i++) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var defs = new (string Key, string Label, string Glyph)[]
        {
            ("strokes", "Pen strokes", ""),
            ("pages", "Notes", ""),
            ("notebooks", "Notebooks", ""),
            ("words", "Words typed", ""),
            ("handwritten", "Handwritten notes", ""),
            ("todos", "To-dos done", ""),
        };
        for (int i = 0; i < defs.Length; i++)
        {
            var tile = StatTile(defs[i].Key, defs[i].Label, defs[i].Glyph);
            Grid.SetColumn(tile, i % 3);
            Grid.SetRow(tile, i / 3);
            tiles.Children.Add(tile);
        }
        panel.Children.Add(tiles);
        ShowStats(null);
        return panel;
    }

    private FrameworkElement StatTile(string key, string label, string glyph)
    {
        var value = new TextBlock { FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Palette.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis };
        _statValues[key] = value;
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(value);
        var icon = new FontIcon { Glyph = glyph, FontSize = 14, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 4, 0, 0) };
        Grid.SetColumn(icon, 1);
        top.Children.Add(icon);
        var tile = new StackPanel
        {
            Padding = new Thickness(12, 8, 10, 10), CornerRadius = new CornerRadius(6),
            Background = Palette.Get("SubtleFillColorTertiaryBrush"),
            Children = { top, new TextBlock { Text = label, FontSize = 12, Foreground = Palette.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis } },
        };
        AutomationProperties.SetName(tile, label);
        return tile;
    }

    private async void RefreshStats()
    {
        var version = ++_statsVersion;
        try
        {
            var stats = await Task.Run(() => LibraryStats.Compute(_store));
            if (version == _statsVersion) ShowStats(stats);
        }
        catch (Exception ex)
        {
            App.Log("Couldn't count statistics: " + ex.Message);
            if (version == _statsVersion) _inkCaption.Text = "Couldn't count your notes: " + ex.Message;
        }
    }

    private void ShowStats(LibraryStats? s)
    {
        string N(int n) => s is null ? "…" : n.ToString("N0");
        _inkValue.Text = s is null ? "…" : LibraryStats.FormatLength(s.InkMetres);
        if (s is null) _inkCaption.Text = "Counting…";
        else
        {
            var caption = LibraryStats.Comparison(s.InkMetres);
            if (s.HighlighterLength > 0) caption += $", plus {LibraryStats.FormatLength(s.HighlighterMetres)} of highlighter";
            _inkCaption.Text = caption + ".";
        }
        void Set(string key, string text) { if (_statValues.TryGetValue(key, out var t)) t.Text = text; }
        Set("strokes", N(s?.Strokes ?? 0));
        Set("pages", N(s?.Pages ?? 0));
        Set("notebooks", N(s?.Notebooks ?? 0));
        Set("words", N(s?.Words ?? 0));
        Set("handwritten", N(s?.HandwrittenPages ?? 0));
        Set("todos", s is null ? "…" : s.ChecklistItems == 0 ? "0" : $"{s.ChecklistDone:N0}/{s.ChecklistItems:N0}");
    }

    // =====================================================================  recent notes

    private FrameworkElement BuildRecent() => _recent;

    private void RefreshRecent()
    {
        _recent.Children.Clear();
        var items = new List<(Quill.Core.Model.Page Page, string Where)>();
        foreach (var nb in _store.GetNotebooks())
            foreach (var s in _store.GetSections(nb.Id))
                foreach (var p in _store.GetPages(s.Id))
                    items.Add((p, $"{nb.Title} › {s.Title}"));
        foreach (var (page, where) in items.OrderByDescending(i => i.Page.UpdatedAt).Take(RecentCount))
            _recent.Children.Add(RecentRow(page.Id, page.DisplayTitle, where, Friendly(page.UpdatedAt)));
        if (items.Count == 0) _recent.Children.Add(Muted("No notes yet. Use New in the sidebar to start one."));
    }

    private Button RecentRow(string id, string title, string where, string when)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new FontIcon { Glyph = "", FontSize = 16, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, Foreground = Palette.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = where, FontSize = 12, Foreground = Palette.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var time = new TextBlock { Text = when, FontSize = 12, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(time, 2);
        grid.Children.Add(time);

        var b = new Button
        {
            Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(b, $"{title}, {where}, edited {when}");
        b.Click += (_, _) => PageOpened?.Invoke(id);
        return b;
    }

    // =====================================================================  changelog and feedback

    /// <summary>Changelog and Submit feedback stacked in one widget, each a section that starts collapsed.</summary>
    private FrameworkElement BuildUpdates()
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(Collapsible("Changelog", "What's new in each update", "\uE81C", BuildChangelog()));
        panel.Children.Add(new Border { Height = 1, Background = Palette.Get("DividerStrokeColorDefaultBrush"), Margin = new Thickness(0, 2, 0, 2) });
        panel.Children.Add(Collapsible("Submit feedback", "Report a bug or share an idea", "\uED15", BuildFeedback()));
        return panel;
    }

    /// <summary>A header you tap to show or hide <paramref name="body"/>. Starts collapsed.</summary>
    private static FrameworkElement Collapsible(string title, string hint, string glyph, FrameworkElement body)
    {
        var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, Foreground = Palette.TextPrimary, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        text.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = Palette.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        head.Children.Add(text);
        Grid.SetColumn(chevron, 2);
        head.Children.Add(chevron);

        var toggle = new Button
        {
            Content = head, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        body.Visibility = Visibility.Collapsed;
        body.Margin = new Thickness(8, 6, 8, 8);
        AutomationProperties.SetName(toggle, $"{title}, collapsed");
        toggle.Click += (_, _) =>
        {
            var open = body.Visibility != Visibility.Visible;
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Glyph = open ? "\uE70D" : "\uE76C";
            AutomationProperties.SetName(toggle, $"{title}, {(open ? "expanded" : "collapsed")}");
        };
        return new StackPanel { Children = { toggle, body } };
    }

    private FrameworkElement BuildChangelog()
    {
        var panel = new StackPanel { Spacing = 14, Padding = new Thickness(0, 0, 12, 0) };
        var entries = Changelog.Parse(ReadChangelog());
        if (entries.Count == 0) panel.Children.Add(Muted("No changelog in this build."));
        foreach (var e in entries)
        {
            var entry = new StackPanel { Spacing = 4 };
            var head = new Grid { ColumnSpacing = 8 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = e.Title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Foreground = Palette.TextPrimary, TextWrapping = TextWrapping.Wrap });
            var date = new TextBlock { Text = FriendlyDate(e.Date), FontSize = 12, Foreground = Palette.TextSecondary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(date, 1);
            head.Children.Add(date);
            entry.Children.Add(head);
            foreach (var item in e.Items)
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock { Text = "•", Foreground = Palette.Get("AccentTextFillColorPrimaryBrush") });
                var t = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap, Foreground = Palette.TextSecondary, FontSize = 13 };
                Grid.SetColumn(t, 1);
                row.Children.Add(t);
                entry.Children.Add(row);
            }
            panel.Children.Add(entry);
        }

        var outer = new StackPanel { Spacing = 10 };
        outer.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 360 });
        outer.Children.Add(Muted(UpdateChecker.VersionLabel is { } v ? $"You're on {v.ToLowerInvariant()}." : "Developer build."));
        return outer;
    }

    private static string ReadChangelog()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Quill.CHANGELOG.md");
        if (s is null) return "";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    // =====================================================================  feedback

    private FrameworkElement BuildFeedback()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Muted(FeedbackSender.IsConfigured
            ? "Found a bug or have an idea? It goes straight to the developer's inbox."
            : "Found a bug or have an idea? Sending isn't set up in this build, so copy it and send it however you like."));

        var kind = new ComboBox { ItemsSource = new List<string> { "Bug", "Idea", "Other" }, SelectedIndex = 0, MinWidth = 110 };
        AutomationProperties.SetName(kind, "Kind of feedback");
        var summary = new TextBox { PlaceholderText = "Summary", HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(summary, "Summary");
        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.Children.Add(kind);
        Grid.SetColumn(summary, 1);
        top.Children.Add(summary);
        panel.Children.Add(top);

        var details = new TextBox
        {
            PlaceholderText = "What happened, or what would you like? For a bug, what did you do just before?",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(details, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(details, "Details");
        panel.Children.Add(details);

        // Optional: leave an email address so the developer can write back.
        var wantsReply = new CheckBox { Content = "I'd like a reply", IsChecked = false, Foreground = Palette.TextPrimary };
        var email = new TextBox { PlaceholderText = "Your email address", InputScope = EmailScope(), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(email, "Your email address");
        var emailNote = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = Palette.TextSecondary,
            Text = "Only used to reply to this feedback." };
        wantsReply.Checked += (_, _) => { email.Visibility = emailNote.Visibility = Visibility.Visible; email.Focus(FocusState.Programmatic); };
        wantsReply.Unchecked += (_, _) => email.Visibility = emailNote.Visibility = Visibility.Collapsed;
        panel.Children.Add(wantsReply);
        panel.Children.Add(email);
        panel.Children.Add(emailNote);

        var info = new CheckBox { Content = "Include app version and Windows info", IsChecked = true, Foreground = Palette.TextPrimary };
        panel.Children.Add(info);

        var sendLabel = new TextBlock { Text = "Send" };
        var send = new Button
        {
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "", FontSize = 14 }, sendLabel } },
            IsEnabled = false, Visibility = FeedbackSender.IsConfigured ? Visibility.Visible : Visibility.Collapsed,
        };
        var copy = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new FontIcon { Glyph = "", FontSize = 14 }, new TextBlock { Text = "Copy" } } },
            IsEnabled = false, Visibility = FeedbackSender.IsConfigured ? Visibility.Collapsed : Visibility.Visible,
        };
        var sending = false;
        void UpdateButtons()
        {
            var hasText = summary.Text.Trim().Length > 0 || details.Text.Trim().Length > 0;
            var emailOk = wantsReply.IsChecked != true || Feedback.IsValidEmail(email.Text);
            send.IsEnabled = hasText && emailOk && !sending;
            copy.IsEnabled = hasText;
            emailNote.Text = wantsReply.IsChecked == true && email.Text.Trim().Length > 0 && !emailOk
                ? "That doesn't look like an email address yet."
                : "Only used to reply to this feedback.";
        }
        summary.TextChanged += (_, _) => UpdateButtons();
        details.TextChanged += (_, _) => UpdateButtons();
        email.TextChanged += (_, _) => UpdateButtons();
        wantsReply.Checked += (_, _) => UpdateButtons();
        wantsReply.Unchecked += (_, _) => UpdateButtons();

        FeedbackKind Kind() => (FeedbackKind)Math.Max(0, kind.SelectedIndex);
        string? Info() => info.IsChecked == true ? AppInfo() : null;

        send.Click += async (_, _) =>
        {
            sending = true;
            sendLabel.Text = "Sending…";
            UpdateButtons();
            var fields = Feedback.FormFields(Kind(), summary.Text, details.Text, Info(), wantsReply.IsChecked == true ? email.Text : null);
            var error = await FeedbackSender.SendAsync(fields);
            sending = false;
            sendLabel.Text = "Send";
            if (error is null)
            {
                Message?.Invoke(wantsReply.IsChecked == true ? "Thanks! Your feedback was sent, and you'll hear back by email." : "Thanks! Your feedback was sent.", InfoBarSeverity.Success);
                summary.Text = details.Text = "";
            }
            else
            {
                CopyText(Feedback.PlainText(Feedback.Title(Kind(), summary.Text), Feedback.Body(details.Text, Info())), quiet: true);
                Message?.Invoke("Couldn't send your feedback: " + error + " It's on the clipboard so it isn't lost.", InfoBarSeverity.Error);
            }
            UpdateButtons();
        };
        copy.Click += (_, _) =>
        {
            if (CopyText(Feedback.PlainText(Feedback.Title(Kind(), summary.Text), Feedback.Body(details.Text, Info()))))
                Message?.Invoke("Feedback copied. Paste it into an email or message.", InfoBarSeverity.Success);
        };

        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { send, copy } });
        return panel;
    }

    private static InputScope EmailScope()
    {
        var scope = new InputScope();
        scope.Names.Add(new InputScopeName(InputScopeNameValue.EmailNameOrAddress));
        return scope;
    }

    private bool CopyText(string text, bool quiet = false)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(text);
            Clipboard.SetContent(data);
            return true;
        }
        catch (Exception ex)
        {
            if (!quiet) Message?.Invoke("Couldn't copy: " + ex.Message, InfoBarSeverity.Error);
            return false;
        }
    }

    private static string AppInfo()
    {
        var build = UpdateChecker.ReleaseVersion ?? (UpdateChecker.InstalledVersion is { Length: > 0 } v ? v[..Math.Min(7, v.Length)] : "developer build");
        return $"Quill {build} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}";
    }

    // =====================================================================  helpers

    private static TextBlock Muted(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Palette.TextSecondary };

    private static string Friendly(DateTimeOffset d)
    {
        var local = d.ToLocalTime();
        var days = (DateTime.Today - local.Date).TotalDays;
        return days switch
        {
            < 1 => local.ToString("h:mm tt"),
            < 2 => "Yesterday",
            < 7 => local.ToString("dddd"),
            _ => local.Year == DateTime.Today.Year ? local.ToString("d MMM") : local.ToString("d MMM yyyy"),
        };
    }

    private static string FriendlyDate(string iso) =>
        DateTime.TryParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? (d.Year == DateTime.Today.Year ? d.ToString("d MMM") : d.ToString("d MMM yyyy"))
            : iso;
}
