using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Quill.App.Editor;

/// <summary>
/// The page's title and date at the top left, at the start of the formatting bar's row, for people who don't want them
/// on the page (Settings → General). Being in that row, it never covers the page, however far that is zoomed in.
/// </summary>
public sealed class CornerHeader : Grid
{
    private const double LeftGap = 40, TopGap = 24, RightGap = 8, Narrowest = 180, Widest = 320, ButtonWidth = 28;

    /// <summary>How tall the formatting bar's row has to be to hold the header and the space above it.</summary>
    public const double RowHeight = 64;

    private readonly TextBlock _name;
    private readonly TextBlock _date;
    private readonly StackPanel _titleRow;
    private bool _editing;

    /// <summary>For renaming. Hidden until then: a read-only text box can't shorten a long title with "…".</summary>
    public TextBox TitleBox { get; }

    /// <param name="editButton">The pencil, shown right after the title.</param>
    public CornerHeader(Button editButton)
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(LeftGap, TopGap, 0, 0);
        Visibility = Visibility.Collapsed;

        _name = new TextBlock
        {
            FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(_name, AccessibilityView.Raw); // the text box says the same
        _date = new TextBlock { FontSize = 11, Foreground = Palette.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis };

        editButton.Width = ButtonWidth;
        editButton.Height = 20;
        editButton.Margin = new Thickness(0);
        editButton.VerticalAlignment = VerticalAlignment.Center;
        _titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _name, editButton } };

        TitleBox = new TextBox
        {
            FontSize = 14, MinWidth = 0, MinHeight = 0, Width = Widest - ButtonWidth, Height = 30, Padding = new Thickness(7, 4, 4, 2),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Margin = new Thickness(-8, 0, 0, 0), // its text starts where the title does
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        TitleBox.Resources["TextControlBorderBrushFocused"] = Palette.Get("ControlStrongStrokeColorDefaultBrush");

        Children.Add(TitleBox);
        Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _titleRow, _date } });
    }

    public void SetTitle(string title)
    {
        var untitled = string.IsNullOrWhiteSpace(title);
        _name.Text = untitled ? "Untitled page" : title;
        _name.Opacity = untitled ? 0.6 : 1;
        ToolTipService.SetToolTip(_name, _name.Text); // the whole title, when it's cut short
    }

    public void SetDate(string date)
    {
        _date.Text = date;
        ToolTipService.SetToolTip(_date, date);
    }

    /// <summary>Swaps the title and date for the text box while renaming; the button stays, as "Done".</summary>
    public void SetEditing(bool editing)
    {
        TitleBox.Opacity = editing ? 1 : 0;
        _name.Visibility = _date.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        _editing = editing;
        PlaceButton();
    }

    /// <summary>While renaming, the row holds only the button, which goes right after the text box.</summary>
    private void PlaceButton() => _titleRow.Margin = new Thickness(_editing ? TitleBox.Width - 4 : 0, 0, 0, 0);

    /// <summary>
    /// Fits the header beside the formatting tools, which are <paramref name="tools"/> wide and centred in
    /// <paramref name="row"/>. Returns how much of the row's left end it takes, the same for every title, so the tools
    /// stay still from one page to the next.
    /// </summary>
    public double FitBeside(double tools, double row)
    {
        var width = Math.Clamp(row - tools - LeftGap - RightGap, Narrowest, Widest);
        _name.MaxWidth = width - ButtonWidth - 2;
        _date.MaxWidth = width;
        TitleBox.Width = width - ButtonWidth;
        PlaceButton();
        return LeftGap + width + RightGap;
    }
}
