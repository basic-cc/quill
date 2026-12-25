using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using Color = Windows.UI.Color;

namespace Quill.App;

/// <summary>
/// The app's own colours, for brushes assigned from C#. <c>Application.Current.Resources</c> follows the Windows
/// theme, not the window's, so these shared brushes are recoloured in place by <see cref="Apply"/> when the window's
/// theme changes. Light mode is a slate palette meeting WCAG AA; dark mode keeps the Fluent values.
/// </summary>
public static class Palette
{
    // ---- light-mode slate scale (cool greys, a touch of blue)
    public const uint Page = 0xFFFDFDFE;          // the page you write on
    public const uint Chrome = 0xFFF3F5F8;        // title bar, sidebar, formatting bar, settings and explorer backdrop
    public const uint Raised = 0xFFF8F9FB;        // floating pen bar, menus, dropdown lists
    public const uint Field = 0xFFE8EBF0;         // inside of search boxes, text boxes and dropdowns
    public const uint FieldHover = 0xFFE1E5EB;
    public const uint FieldPressed = 0xFFD9DEE5;
    public const uint FieldDisabled = 0xFFEFF1F4;
    public const uint Stroke = 0xFFD5DAE1;        // control and card edges
    public const uint StrokeStrong = 0xFFB9C0CA;  // hovered edges
    public const uint Divider = 0xFFE0E4EA;
    public const uint Ink = 0xFF1B1F24;           // primary text and icons: 16.3:1 on Page, 15.2:1 on Chrome
    public const uint InkMuted = 0xFF4A5361;      // subtext: 7.6:1 on Page, 7.1:1 on Chrome, 6.5:1 on Field
    public const uint InkDisabled = 0xFF7A8391;   // disabled icons: 3.5:1 on Chrome (still clearly "off")
    public const uint InkResting = 0xFF5B6472;    // formatting-bar icons with no text selected: 5.5:1 on Chrome
    public const uint Grip = 0xFF7F8897;          // drag grips and handles: 3.4:1 on Raised

    private sealed record Entry(SolidColorBrush Brush, uint Light, uint Dark);

    private static readonly Dictionary<string, Entry> Map = new();
    private static readonly UISettings Ui = new();
    private static readonly SolidColorBrush Fallback = new(Microsoft.UI.Colors.Gray);

    public static bool IsDark { get; private set; }

    /// <summary>Raised after the colours change (for code that draws with raw colours rather than brushes).</summary>
    public static event Action? Changed;

    static Palette()
    {
        // Fluent resource names, so call sites read the same as the XAML theme resources they replace.
        Def("LayerFillColorDefaultBrush", Chrome, 0x4C3A3A3A);
        Def("CardBackgroundFillColorDefaultBrush", 0xFFFFFFFF, 0x0DFFFFFF);
        Def("CardBackgroundFillColorSecondaryBrush", Raised, 0x08FFFFFF);
        Def("CardStrokeColorDefaultBrush", Stroke, 0x19000000);
        Def("ControlStrokeColorDefaultBrush", Stroke, 0x12FFFFFF);
        Def("ControlStrongStrokeColorDefaultBrush", Grip, 0x8BFFFFFF);
        Def("DividerStrokeColorDefaultBrush", Divider, 0x15FFFFFF);
        Def("SubtleFillColorSecondaryBrush", 0x140F172A, 0x0FFFFFFF);
        Def("SubtleFillColorTertiaryBrush", 0x0B0F172A, 0x0AFFFFFF);
        Def("AcrylicInAppFillColorDefaultBrush", Raised, 0xF22C2C2C);
        Def("LayerSolidBrush", Chrome, 0xFF202020);
        Def("SidebarHoverBrush", 0xFFFFFFFF, 0xFF383838); // the sidebar, a little lighter under the mouse
        Def("SurfaceStrokeColorFlyoutBrush", Stroke, 0x33000000);
        Def("SolidBackgroundFillColorBaseBrush", Page, 0xFF202020);
        Def("TextFillColorPrimaryBrush", Ink, 0xFFFFFFFF);
        Def("TextFillColorSecondaryBrush", InkMuted, 0xC5FFFFFF);
        Def("TextFillColorDisabledBrush", InkDisabled, 0x5DFFFFFF);
        // Accent entries are filled in from the Windows accent colour by Apply.
        Def("AccentFillColorDefaultBrush", 0xFF005FB8, 0xFF60CDFF);
        Def("AccentTextFillColorPrimaryBrush", 0xFF003E92, 0xFF99EBFF);
        Def("AccentSubtleFillBrush", 0x1F005FB8, 0x2960CDFF);
        Def("ToolSelectedFill", 0x1F005FB8, 0x0FFFFFFF); // the pill behind the active pen-bar tool
        // The write-over-text button while it's on: orange, so it can't be mistaken for the selected tool. The fill is
        // see-through to let the button's hover show. Icon on fill: about 5:1 in both themes.
        Def("WriteOverTextIcon", 0xFF9A3000, 0xFFFFD9A0);
        Def("WriteOverTextFill", 0x70FF9A1F, 0x59FF9A1F);
        Def("GripFill", Grip, 0x4CFFFFFF);
        Def("PageDivider", 0xFF9AA3B0, 0x66FFFFFF); // dashed lines between PDF pages: 2.5:1 on Page, there but quiet
        Def("FooterButtonFill", Field, 0x0FFFFFFF); // buttons under a drawing area
        Def("PaperPillFill", Raised, 0xFF2B2B2B);     // behind buttons that sit on a PDF page: solid, as the paper is always white
        Def("PaperPillStroke", StrokeStrong, 0xFF4A4A4A);

        // The tour (Onboarding): its card, the little pictures on it, and what dims the window around the part it shows.
        Def("TourScrim", 0x34303A4A, 0x73000000);
        Def("TourCard", 0xFFFFFFFF, 0xFF2D2D2D);
        Def("TourStage", 0xFFEDF1F7, 0xFF232323);
        Def("TourPaper", Page, 0xFF2D2D2D);
        Def("TourArea", 0xFFF1F4F8, 0xFF383838);
        Def("TourLine", 0xFFD5DAE1, 0xFF565656);
        Def("TourInk", 0xFF1F5FE0, 0xFF7FB2FF);
        Def("TourPaperInk", 0xFF1F5FE0, 0xFF1F5FE0);  // on a PDF page, which stays white
        Def("TourPointer", 0x401F5FE0, 0x5060CDFF);
        Def("TourOnAccent", 0xFFFFFFFF, 0xFF000000);  // text on the accent colour

        // Surfaces that are see-through (Mica) in dark mode and solid slate in light mode.
        Def("WindowBackground", Chrome, 0x00000000);
        Def("PageBackground", Page, 0x00000000);
        Def("ChromeBackground", Chrome, 0x00000000);
        // Page layout: sheets of paper on a slightly darker desk.
        Def("PageDesk", 0xFFE9ECF1, 0x00000000);
        Def("PageSheet", Page, 0x0FFFFFFF);
        Def("PageSheetStroke", Stroke, 0x19FFFFFF);
    }

    private static void Def(string key, uint light, uint dark) =>
        Map[key] = new Entry(new SolidColorBrush(ToColor(dark)), light, dark);

    public static Color ToColor(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static SolidColorBrush Solid(uint argb) => new(ToColor(argb));

    /// <summary>The shared, theme-following brush for a key (a Fluent brush name or one of the app's own).</summary>
    public static Brush Get(string key, string? fallbackKey = null)
    {
        if (Map.TryGetValue(key, out var e)) return e.Brush;
        if (fallbackKey is not null && Map.TryGetValue(fallbackKey, out var f)) return f.Brush;
        try
        {
            if (Application.Current.Resources[key] is Brush b) return b;
        }
        catch
        {
            // Not a known resource either.
        }
        return Fallback;
    }

    public static Brush WindowBackground => Get("WindowBackground");
    public static Brush PageBackground => Get("PageBackground");
    public static Brush ChromeBackground => Get("ChromeBackground");
    public static Brush TextPrimary => Get("TextFillColorPrimaryBrush");
    public static Brush TextSecondary => Get("TextFillColorSecondaryBrush");

    /// <summary>Light-mode overrides for icon buttons on the grey bars: slate hover, near-black icons, readable disabled icons.</summary>
    public static ResourceDictionary LightToolbarButtons()
    {
        var d = new ResourceDictionary();
        void Set(uint argb, params string[] keys) { foreach (var k in keys) d[k] = Solid(argb); }
        Set(0x120F172A, "ButtonBackgroundPointerOver");
        Set(0x1F0F172A, "ButtonBackgroundPressed");
        Set(0x00000000, "ButtonBackgroundDisabled", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed", "ButtonBorderBrushDisabled");
        Set(Ink, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed");
        Set(InkDisabled, "ButtonForegroundDisabled");
        return d;
    }

    /// <summary>Dark-mode values for icon buttons on dark surfaces: white icons (about 15:1), a soft white hover, readable disabled icons.</summary>
    public static ResourceDictionary DarkToolbarButtons()
    {
        var d = new ResourceDictionary();
        void Set(uint argb, params string[] keys) { foreach (var k in keys) d[k] = Solid(argb); }
        Set(0x1FFFFFFF, "ButtonBackgroundPointerOver");
        Set(0x14FFFFFF, "ButtonBackgroundPressed");
        Set(0x00000000, "ButtonBackgroundDisabled", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed", "ButtonBorderBrushDisabled");
        Set(0xFFFFFFFF, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed");
        Set(0x8BFFFFFF, "ButtonForegroundDisabled");
        return d;
    }

    /// <summary>Switches every shared brush to the light or dark colours.</summary>
    public static void Apply(bool dark)
    {
        IsDark = dark;
        UpdateAccent();
        foreach (var e in Map.Values)
            e.Brush.Color = ToColor(dark ? e.Dark : e.Light);
        Changed?.Invoke();
    }

    /// <summary>Follows the Windows accent colour, using the same shades Fluent picks for each theme.</summary>
    private static void UpdateAccent()
    {
        try
        {
            static uint U(Color c) => (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B;
            var dark1 = U(Ui.GetColorValue(UIColorType.AccentDark1));
            var dark2 = U(Ui.GetColorValue(UIColorType.AccentDark2));
            var light2 = U(Ui.GetColorValue(UIColorType.AccentLight2));
            var light3 = U(Ui.GetColorValue(UIColorType.AccentLight3));
            Map["AccentFillColorDefaultBrush"] = Map["AccentFillColorDefaultBrush"] with { Light = dark1, Dark = light2 };
            Map["AccentTextFillColorPrimaryBrush"] = Map["AccentTextFillColorPrimaryBrush"] with { Light = dark2, Dark = light3 };
            Map["AccentSubtleFillBrush"] = Map["AccentSubtleFillBrush"] with { Light = 0x1F000000 | (dark1 & 0xFFFFFF), Dark = 0x29000000 | (light2 & 0xFFFFFF) };
            Map["ToolSelectedFill"] = Map["ToolSelectedFill"] with { Light = 0x1F000000 | (dark1 & 0xFFFFFF) };
        }
        catch
        {
            // Keep the default Windows blue.
        }
    }

    /// <summary>
    /// Light-mode overrides for the built-in controls' own theme resources (these are resolved per element, so
    /// they follow the window's theme). Grey fields instead of white ones, and grey menus and dropdown lists.
    /// Dark mode keeps the Fluent defaults.
    /// </summary>
    public static ResourceDictionary LightControlResources()
    {
        var d = new ResourceDictionary();
        void Set(uint argb, params string[] keys) { foreach (var k in keys) d[k] = Solid(argb); }

        Set(Field, "TextControlBackground", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundFocused",
            "ComboBoxBackgroundUnfocused", "ComboBoxFocusedDropDownBackgroundPointerOver");
        Set(FieldHover, "TextControlBackgroundPointerOver", "ComboBoxBackgroundPointerOver");
        Set(FieldPressed, "ComboBoxBackgroundPressed", "ComboBoxFocusedDropDownBackgroundPointerPressed");
        Set(FieldDisabled, "TextControlBackgroundDisabled", "ComboBoxBackgroundDisabled");
        Set(Stroke, "TextControlBorderBrush", "ComboBoxBorderBrush", "ComboBoxBorderBrushFocused", "ComboBoxBorderBrushUnfocused");
        Set(StrokeStrong, "TextControlBorderBrushPointerOver", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed");
        Set(InkMuted, "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver",
            "TextControlPlaceholderForegroundFocused", "ComboBoxPlaceHolderForeground", "TextControlButtonForeground",
            "TextControlButtonForegroundPointerOver", "ComboBoxDropDownGlyphForeground");
        Set(Ink, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused", "ComboBoxForeground",
            "ComboBoxForegroundPointerOver", "ComboBoxForegroundFocused");
        Set(InkDisabled, "TextControlForegroundDisabled", "TextControlPlaceholderForegroundDisabled", "ComboBoxForegroundDisabled");

        // Dropdown lists, menus, flyouts and the search suggestions.
        Set(Raised, "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground",
            "AutoSuggestBoxSuggestionsListBackground", "CommandBarFlyoutBackground");
        Set(Stroke, "ComboBoxDropDownBorderBrush", "MenuFlyoutPresenterBorderBrush", "FlyoutBorderThemeBrush",
            "AutoSuggestBoxSuggestionsListBorderBrush");
        return d;
    }
}
