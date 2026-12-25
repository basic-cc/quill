using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.App.Ink;
using Windows.Foundation;
using static Quill.App.Onboarding.TourScene;

namespace Quill.App.Onboarding;

/// <summary>The tour's animations, one for each card. Each is a tiny Quill page or sidebar, 328 by 168.</summary>
public static class TourScenes
{
    private const string Muted = "TextFillColorSecondaryBrush", Accent = "AccentFillColorDefaultBrush", AccentText = "AccentTextFillColorPrimaryBrush";

    private static Border Paper(double width, double height) => Box(width, height, "TourPaper");

    /// <summary>A row of a small menu, with the blue highlight behind it returned to switch on.</summary>
    private static (Grid Row, Border Highlight) MenuRow(string text, double width, double height, string? icon = null)
    {
        var highlight = Box(width, height, "AccentSubtleFillBrush", 4, null);
        var label = Text(text, 11);
        label.VerticalAlignment = VerticalAlignment.Center;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Padding = new Thickness(7, 0, 0, 0) };
        if (icon is not null) line.Children.Add(Glyph(icon, 13));
        line.Children.Add(label);
        return (new Grid { Width = width, Height = height, Children = { highlight, line } }, highlight);
    }

    /// <summary>A small menu that opens at a point. Rows are 24 high, starting 4 below its top.</summary>
    private static (Border Menu, Border[] Highlights) Menu(double width, params (string? Icon, string Text)[] items)
    {
        var rows = items.Select(i => MenuRow(i.Text, width - 10, 24, i.Icon)).ToArray();
        var panel = new StackPanel { Padding = new Thickness(4) };
        foreach (var r in rows) panel.Children.Add(r.Row);
        var menu = Box(width, items.Length * 24 + 10, "TourCard", 7);
        menu.Child = panel;
        return (menu, rows.Select(r => r.Highlight).ToArray());
    }

    /// <summary>Typing makes text; the pen opens a writing area below it.</summary>
    public static TourScene TypeOrWrite()
    {
        var s = new TourScene { Length = 7.6, Rest = 6.4 };
        s.Put(Paper(284, 144), 22, 12);
        var title = new Typed(s, Text("Heat engines", 16, bold: true), 40, 22);
        var line = new Typed(s, Text("Efficiency depends on two temperatures.", 11), 40, 48);
        var area = s.Put(Box(248, 68, "TourArea", 6), 40, 74);
        var ink = new Written(s, "W = Qh - Qc", 26, 58, 88);
        var pen = new Pen(s);
        s.Draw = t =>
        {
            title.At(t, 0.4, 1.3, 1.4);
            line.At(t, 1.6, 2.9, 3.1);
            area.Opacity = Ramp(t, 3.3, 3.55);
            Shift(area, 0, 8 * (1 - Glide(t, 3.3, 3.6)));
            ink.Reveal(Ramp(t, 3.6, 5.5));
            pen.Follow(t, 3.6, 5.5, ink.Tip);
        };
        return s;
    }

    /// <summary>The same pen writes below the text, then, with the button switched, on top of it.</summary>
    public static TourScene NextToOrOver()
    {
        var s = new TourScene { Length = 8.6, Rest = 7.6 };
        s.Put(Paper(284, 108), 22, 50);
        const double textX = 40, y1 = 58;
        var first = s.Put(Text("Heat flows from hot to cold.", 13), textX, y1);
        s.Put(Text("It never turns back.", 13), textX, y1 + 20);
        var area = s.Put(Box(248, 44, "TourArea", 6), textX, 106);
        var note = new Written(s, "2nd law!", 21, 54, 112);
        double Until(string text) => WidthOf(Text(text, 13));
        double hot = textX + Until("Heat flows from\u00A0"), hotWidth = Until("hot"), never = textX + Until("It\u00A0"), neverWidth = Until("never");
        var ring = new Stroke(s, Ring(hot + hotWidth / 2, y1 + 9.5, hotWidth / 2 + 9, 12));
        var under = new Stroke(s, Underline(never, y1 + 38, neverWidth));

        // The button as it looks on the pen bar, with what it's set to beside it.
        s.Put(Box(156, 32, "TourCard", 12), 86, 9);
        var on = s.Put(Box(28, 28, "ToolSelectedFill", 8, null), 88, 11, 0);
        var beside = s.Put(Glyph(IconPaths.DrawingArea, 17), 93.5, 16.5);
        var over = s.Put(Glyph(IconPaths.WriteOverText, 17, AccentText), 93.5, 16.5, 0);
        var besideLabel = s.Put(Text("Next to text", 12), 126, 16);
        var overLabel = s.Put(Text("Over text", 12, bold: true, color: AccentText), 126, 16, 0);

        var pen = new Pen(s);
        var finger = new Pointer(s);
        s.Draw = t =>
        {
            area.Opacity = Ramp(t, 0.5, 0.8);
            note.Reveal(Ramp(t, 0.8, 2.2));
            var switched = Ramp(t, 3.5, 3.65);
            on.Opacity = over.Opacity = overLabel.Opacity = switched;
            beside.Opacity = besideLabel.Opacity = 1 - switched;
            finger.Tap(t, 3.5, 102, 25);
            ring.Reveal(Ramp(t, 4.6, 5.6));
            under.Reveal(Ramp(t, 6.2, 6.8));
            if (t < 3.2) pen.Follow(t, 0.8, 2.2, note.Tip);
            else pen.Follow(t, (4.6, 5.6, ring.Tip), (6.2, 6.8, under.Tip));
        };
        return s;
    }

    /// <summary>A block is dragged up by its blue grip, and the ink on it comes along.</summary>
    public static TourScene DragInk()
    {
        var s = new TourScene { Length = 6.6, Rest = 1.0 };
        const double top = 24, step = 62, x = 66;
        s.Put(Paper(284, 144), 22, 12);
        var drop = s.Put(Box(226, 2.5, Accent, 1.25, null), x - 4, top - 4, 0);

        TourScene Part() => s.Put(new TourScene { Length = 1, Rest = 0, Width = 262, Height = step - 4, Clip = null }, 0, 0);
        var other = Part();
        other.Put(Text("First law", 13, bold: true), x, top + 4);
        other.Put(Line(180), x, top + 29);
        other.Put(Line(130), x, top + 40);

        var block = Part();
        var lift = block.Put(Box(262, step - 6, "TourCard", 7), 34, top + step - 4, 0);
        block.Put(Text("Second law", 13, bold: true), x, top + step + 4);
        block.Put(Line(190), x, top + step + 29);
        block.Put(Line(110), x, top + step + 40);
        var width = WidthOf(Text("Second law", 13, bold: true));
        new Stroke(block, Ring(x + width / 2, top + step + 14, width / 2 + 10, 14)).Reveal(1);
        new Written(block, "exam!", 20, x + width + 26, top + step).Reveal(1);
        var grip = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Child = new FontIcon { Glyph = "\uE76F", FontSize = 14, Foreground = Palette.Get(AccentText) } };
        block.Put(grip, 38, top + step + 3);

        var finger = new Pointer(s);
        s.Draw = t =>
        {
            var up = Glide(t, 1.5, 3.0) * -step;
            Shift(block, 0, up);
            Shift(other, 0, Glide(t, 3.1, 3.4) * step);
            var held = During(t, 1.2, 3.3);
            lift.Opacity = held;
            drop.Opacity = During(t, 1.9, 3.2);
            other.Opacity = 1 - 0.55 * held;
            var near = Glide(t, 0.4, 1.0);
            finger.At(49 + 16 * (1 - near), top + step + 14 + up + 16 * (1 - near), During(t, 0.4, 4.1), During(t, 1.1, 3.3, 0.12));
        };
        return s;
    }

    /// <summary>Points at each of a writing area's buttons in turn and says what it does.</summary>
    public static TourScene AreaButtons()
    {
        const double each = 1.25;
        var s = new TourScene { Length = each * 6 + 0.5, Rest = 0.8 };
        const double left = 22, top = 12, width = 284, height = 112;
        s.Put(Box(width, height, "TourArea", 7), left, top);
        new Written(s, "free body diagram", 24, left + 22, top + 14).Reveal(1);
        var buttons = new (string Icon, string Text, double X)[]
        {
            (IconPaths.SquareMousePointer, "Select all the ink here", 0), (IconPaths.Eraser, "Clear the writing", 1), (IconPaths.Trim, "Trim the empty space", 2),
            (IconPaths.More, "Save it as a picture", 3), (IconPaths.Close, "Delete the area", 4), (IconPaths.Plus, "Make more room", -1),
        };
        var parts = buttons.Select(b =>
        {
            const double size = 27;
            var x = b.X < 0 ? left + width / 2 - 28 : left + width - 8 - (5 - b.X) * (size + 3) + 3;
            var y = top + height - size - 8;
            s.Put(Box(size, size, "FooterButtonFill", b.X < 0 ? size / 2 : 6, null), x, y);
            var lit = s.Put(Box(size, size, "AccentSubtleFillBrush", b.X < 0 ? size / 2 : 6, Accent), x, y, 0);
            s.Put(Glyph(b.Icon, 15), x + 6, y + 6);
            var label = Text(b.Text, 13, bold: true);
            s.Put(label, (StageWidth - WidthOf(label)) / 2, 135, 0);
            return (Lit: lit, Label: label);
        }).ToArray();
        s.Draw = t =>
        {
            for (var i = 0; i < parts.Length; i++)
            {
                var now = During(t, 0.2 + i * each, 0.2 + (i + 1) * each, 0.15);
                parts[i].Lit.Opacity = parts[i].Label.Opacity = now;
                Shift(parts[i].Label, 0, 4 * (1 - Glide(t, 0.2 + i * each, 0.5 + i * each)));
            }
        };
        return s;
    }

    /// <summary>"# " makes a heading, "/latex" an equation and "/code" a code block.</summary>
    public static TourScene MarkdownAndSlash()
    {
        var s = new TourScene { Length = 11, Rest = 10 };
        s.Put(Paper(296, 156), 16, 6);
        const double x = 34, y1 = 14, y2 = 47, y3 = 82;
        var hash = new Typed(s, Text("# ", 13), x, y1 + 3);
        var heading = new Typed(s, Text("Heat engines", 18, bold: true), x, y1 - 2);
        var latex = new Typed(s, Text("/latex", 13), x, y2);
        var code = new Typed(s, Text("/code", 13), x, y3);
        var equation = s.Put(Equation(), 0, y2 - 9, 0);
        equation.Width = StageWidth;
        var block = s.Put(Box(260, 36, "TourArea", 6), x, y3 + 6, 0);
        var source = Text("efficiency = 1 - cold / hot", 12);
        source.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        var program = new Typed(s, source, x + 12, y3 + 15);
        var (menu, lit) = Menu(150, (IconPaths.ListChecks, "Checklist"), (IconPaths.FileText, "Code"), (IconPaths.Type, "Math equation"));
        var (found, foundLit) = Menu(150, (IconPaths.Type, "Math equation"));
        var (foundCode, foundCodeLit) = Menu(150, (IconPaths.FileText, "Code"));
        s.Put(menu, x, y2 + 22);
        s.Put(found, x, y2 + 22);
        s.Put(foundCode, x, y3 + 22);
        lit[1].Opacity = lit[2].Opacity = 0;
        foundLit[0].Opacity = foundCodeLit[0].Opacity = 1;
        s.Draw = t =>
        {
            hash.At(t, 0.4, 0.8, 1.0);
            hash.Opacity = t < 1.0 ? 1 : 0;
            heading.At(t < 1.0 ? -1 : t, 1.05, 2.1, 2.5);
            latex.At(t, 2.9, 4.5, 4.9);
            latex.Opacity = t < 4.9 ? 1 : 0;
            menu.Opacity = During(t, 3.15, 3.9, 0.12);
            found.Opacity = During(t, 3.8, 4.95, 0.12);
            equation.Opacity = Ramp(t, 4.95, 5.2);
            code.At(t, 5.9, 6.7, 7.2);
            code.Opacity = t < 7.2 ? 1 : 0;
            foundCode.Opacity = During(t, 6.2, 7.25, 0.12);
            block.Opacity = Ramp(t, 7.2, 7.4);
            program.At(t < 7.4 ? -1 : t, 7.5, 9.0, 9.6);
        };
        return s;
    }

    /// <summary>η = 1 − Tc / Th, set like the app sets LaTeX.</summary>
    private static StackPanel Equation()
    {
        static TextBlock Part(string text, double size = 17, bool italic = true)
        {
            var part = Text(text, size);
            part.FontFamily = new FontFamily("Cambria Math, Cambria");
            part.FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
            // Cambria Math has very tall lines: keep to the letters.
            part.LineHeight = size * 1.15;
            part.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            part.VerticalAlignment = VerticalAlignment.Center;
            return part;
        }
        static StackPanel Temperature(string which) => new()
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { Part("T", 14), new Border { Child = Part(which, 10), Margin = new Thickness(0, 6, 0, 0) } },
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(118, 0, 0, 0),
            Children =
            {
                Part("η"), Part("=", italic: false), Part("1", italic: false), Part("−", italic: false),
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { Temperature("c"), Box(20, 1.2, "TextFillColorPrimaryBrush", 0, null), Temperature("h") },
                },
            },
        };
    }

    /// <summary>The arrow beside New page imports a PDF; the pen writes on it; its buttons resize it and add a page.</summary>
    public static TourScene ImportPdf()
    {
        var s = new TourScene { Length = 9.2, Rest = 7.6 };
        // The page, always white like the real thing.
        var page = s.Put(new TourScene { Length = 1, Rest = 0, Clip = null }, 0, 0);
        const double px = 186, py = 10;
        page.Put(new Border { Width = 118, Height = 148, CornerRadius = new CornerRadius(4), Background = Palette.Solid(0xFFFFFFFF), BorderBrush = Palette.Get("PaperPillStroke"), BorderThickness = new Thickness(1) }, px, py);
        void Bar(double x, double y, double w, double h = 4) =>
            page.Put(new Border { Width = w, Height = h, CornerRadius = new CornerRadius(h / 2), Background = Palette.Solid(0xFFCDD3DB) }, px + x, py + y);
        Bar(12, 14, 58, 7);
        foreach (var (w, y) in new[] { (92, 32), (84, 42), (90, 52), (60, 62) }) Bar(12, y, w);
        var mark = new Stroke(s, Ring(px + 42, py + 65, 38, 9), color: "TourPaperInk");
        var note = new Written(s, "why?", 21, px + 66, py + 74);
        note.Element.Foreground = Palette.Get("TourPaperInk");

        // Its buttons.
        var plate = s.Put(Box(30, 28, "PaperPillFill", 9, "PaperPillStroke"), px + 80, py + 112, 0);
        plate.Child = Glyph(IconPaths.Scaling, 15);
        var plateLit = s.Put(Box(30, 28, "AccentSubtleFillBrush", 9, Accent), px + 80, py + 112, 0);
        var add = s.Put(Box(68, 28, "PaperPillFill", 14, "PaperPillStroke"), px + 8, py + 112, 0);
        add.Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { Glyph(IconPaths.Plus, 12), new Border { Child = Text("Add page", 10), VerticalAlignment = VerticalAlignment.Center } },
        };
        var addLit = s.Put(Box(68, 28, "AccentSubtleFillBrush", 14, Accent), px + 8, py + 112, 0);

        // The sidebar's New page button and the menu on its arrow.
        s.Put(new Border { Width = 104, Height = 28, CornerRadius = new CornerRadius(5, 0, 0, 5), Background = Palette.Get(Accent) }, 22, 128);
        s.Put(Text("+  New page", 11.5, color: "TourOnAccent"), 40, 134);
        s.Put(new Border { Width = 26, Height = 28, CornerRadius = new CornerRadius(0, 5, 5, 0), Background = Palette.Get(Accent) }, 127, 128);
        s.Put(Glyph(IconPaths.ChevronDown, 12, "TourOnAccent"), 134, 136);
        var (menu, lit) = Menu(148, (IconPaths.FilePdf, "Import PDF…"), (IconPaths.FileText, "Import Markdown…"));
        s.Put(menu, 14, 66, 0);
        lit[1].Opacity = 0;
        var labels = new[] { "Write on it", "Resize the page", "Add a blank page below" }.Select(text =>
        {
            var label = Text(text, 13, bold: true);
            label.TextWrapping = TextWrapping.Wrap;
            label.Width = 146;
            return s.Put(label, 24, 52, 0);
        }).ToArray();

        var pen = new Pen(s);
        var finger = new Pointer(s);
        s.Draw = t =>
        {
            menu.Opacity = During(t, 1.0, 2.35, 0.15);
            lit[0].Opacity = Ramp(t, 1.5, 1.7);
            if (t < 1.55) finger.Tap(t, 0.95, 140, 142);
            else finger.At(140 - 60 * Glide(t, 1.55, 1.9), 142 - 60 * Glide(t, 1.55, 1.9), During(t, 1.4, 2.6), Pointer.Pressed(t, 2.1));
            var there = Glide(t, 2.4, 3.0);
            page.Opacity = there;
            Shift(page, 0, 26 * (1 - there));
            mark.Reveal(Ramp(t, 3.5, 4.3));
            note.Reveal(Ramp(t, 4.6, 5.2));
            pen.Follow(t, (3.5, 4.3, mark.Tip), (4.6, 5.2, note.Tip));
            plate.Opacity = add.Opacity = Ramp(t, 5.7, 5.9);
            plateLit.Opacity = During(t, 6.0, 7.3);
            addLit.Opacity = Ramp(t, 7.3, 7.5);
            labels[0].Opacity = During(t, 3.3, 5.7);
            labels[1].Opacity = During(t, 6.0, 7.3);
            labels[2].Opacity = Ramp(t, 7.3, 7.5);
        };
        return s;
    }

    /// <summary>The ⋯ on a page's row opens the export menu; a PDF and then a Markdown file come out.</summary>
    public static TourScene Export()
    {
        var s = new TourScene { Length = 7.4, Rest = 6.4 };
        s.Put(Box(134, 148, "TourCard", 9), 14, 10);
        s.Put(Glyph(IconPaths.ChevronDown, 10, Muted), 23, 25);
        s.Put(Text("Physics", 12, bold: true), 38, 21);
        s.Put(Box(122, 28, "SubtleFillColorSecondaryBrush", 5, null), 20, 44);
        s.Put(Box(2.5, 14, Accent, 1.25, null), 20, 51);
        s.Put(Glyph(IconPaths.FileText, 12), 30, 52);
        s.Put(Text("Heat engines", 11.5), 47, 50);
        s.Put(Glyph(IconPaths.More, 14), 124, 51);
        for (var i = 0; i < 3; i++)
        {
            s.Put(Glyph(IconPaths.FileText, 12, Muted), 30, 80 + i * 24);
            s.Put(Line(56 - i * 9), 47, 84 + i * 24);
        }

        (Border Card, Action<double> At) File(string name, string icon, double x, double from)
        {
            var label = Text(name, 10.5);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var card = Box(78, 66, "TourPaper", 7);
            card.Child = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { Glyph(icon, 24, AccentText), label } };
            s.Put(card, x, 88, 0);
            return (card, t => { card.Opacity = Ramp(t, from, from + 0.25); Shift(card, 0, -22 * (1 - Glide(t, from, from + 0.45))); });
        }
        var pdf = File("Heat.pdf", IconPaths.FilePdf, 156, 2.4);
        var md = File("Heat.md", IconPaths.FileText, 240, 4.4);
        var (menu, lit) = Menu(166, (IconPaths.FilePdf, "Export page as PDF…"), (IconPaths.FileText, "Export as Markdown…"));
        s.Put(menu, 152, 16, 0);
        var finger = new Pointer(s);
        s.Draw = t =>
        {
            menu.Opacity = Ramp(t, 1.0, 1.15);
            lit[0].Opacity = During(t, 1.6, 3.2);
            lit[1].Opacity = Ramp(t, 3.6, 3.8);
            pdf.At(t);
            md.At(t);
            if (t < 1.35) finger.Tap(t, 0.95, 131, 58);
            else
            {
                var over = Glide(t, 1.35, 1.8);
                finger.At(Mix(131, 292, over), Mix(58, 32, over) + 24 * Glide(t, 3.3, 3.8), During(t, 1.2, 5.0), Math.Max(Pointer.Pressed(t, 2.2), Pointer.Pressed(t, 4.2)));
            }
        };
        return s;
    }

    /// <summary>Scrolling at the left edge turns a wheel of pages, and the page changes with it.</summary>
    public static TourScene Flip()
    {
        var s = new TourScene { Length = 7.2, Rest = 0.5 };
        string[] names = { "Kinematics", "Forces", "Energy", "Heat", "Waves", "Optics", "Circuits" };
        const double left = 22, top = 10, height = 148;
        s.Put(Paper(284, height), left, top);
        var titles = names.Select(n => s.Put(Text(n, 17, bold: true), left + 158, top + 24, 0)).ToArray();
        for (var i = 0; i < 4; i++) s.Put(Line(new[] { 100, 88, 96, 60 }[i]), left + 158, top + 56 + i * 14);

        var wheel = s.Put(new Canvas { Width = 284, Height = height, Clip = new RectangleGeometry { Rect = new Rect(0, 0, 284, height) } }, left, top);
        const double hubX = -76, hubY = height / 2, radius = 122, angle = 21, w = 84, h = 34;
        var slices = names.Select(name =>
        {
            var plain = Box(w, h, "TourCard", 6);
            var filled = Box(w, h, Accent, 6, null);
            TextBlock Label(string color)
            {
                var l = Text(name, 11, color: color);
                l.VerticalAlignment = VerticalAlignment.Center;
                l.HorizontalAlignment = HorizontalAlignment.Center;
                return l;
            }
            plain.Child = Label("TextFillColorPrimaryBrush");
            filled.Child = Label("TourOnAccent");
            var place = new CompositeTransform { CenterX = w / 2, CenterY = h / 2 };
            var slice = new Grid { Width = w, Height = h, RenderTransform = place, Children = { plain, filled } };
            wheel.Children.Add(slice);
            return (Place: place, Filled: filled, Slice: slice);
        }).ToArray();
        var finger = new Pointer(s);
        double[] turns = { 1.2, 2.2, 3.2, 4.6, 5.4 };
        int[] direction = { 1, 1, 1, -1, -1 };
        s.Draw = t =>
        {
            double at = 1, nudge = 0;
            for (var i = 0; i < turns.Length; i++)
            {
                at += direction[i] * Glide(t, turns[i], turns[i] + 0.4);
                nudge += direction[i] * During(t, turns[i] - 0.1, turns[i] + 0.4, 0.2);
            }
            for (var i = 0; i < slices.Length; i++)
            {
                var a = (i - at) * angle;
                var (place, filled, slice) = slices[i];
                place.Rotation = a;
                place.TranslateX = hubX + Math.Cos(a * Math.PI / 180) * radius - w / 2;
                place.TranslateY = hubY + Math.Sin(a * Math.PI / 180) * radius - h / 2;
                filled.Opacity = Math.Clamp(1 - Math.Abs(i - at), 0, 1);
                slice.Opacity = Math.Clamp(3.6 - Math.Abs(i - at), 0, 1);
                titles[i].Opacity = Math.Clamp(1 - 2 * Math.Abs(i - at), 0, 1);
                Shift(titles[i], 0, (i - at) * 14);
            }
            finger.At(left + 12, top + height / 2 + 14 * nudge, Ramp(t, 0.2, 0.6));
        };
        return s;
    }

    /// <summary>A lasso around handwriting, "To text", and it's typed.</summary>
    public static TourScene InkToText()
    {
        var s = new TourScene { Length = 6.8, Rest = 1.95 };
        s.Put(Paper(284, 144), 22, 12);
        var ink = new Written(s, "meet at 5 pm", 27, 0, 34);
        var x = (StageWidth - ink.Width) / 2;
        Canvas.SetLeft(ink.Element, x);
        ink.Reveal(1);
        var typed = Text("meet at 5 pm", 18);
        s.Put(typed, (StageWidth - WidthOf(typed)) / 2, 40, 0);
        var lasso = new Stroke(s, Ring(StageWidth / 2, 34 + ink.Height / 2, ink.Width / 2 + 20, ink.Height / 2 + 7), 1.8, Accent, dashed: true);
        var button = s.Put(Box(94, 32, "TourCard", 9), StageWidth / 2 - 47, 108, 0);
        button.Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { Glyph(IconPaths.Type, 15), new Border { Child = Text("To text", 12.5), VerticalAlignment = VerticalAlignment.Center } },
        };
        var pen = new Pen(s);
        var finger = new Pointer(s);
        s.Draw = t =>
        {
            lasso.Reveal(Ramp(t, 0.7, 1.9));
            lasso.Element.Opacity = 1 - Ramp(t, 3.3, 3.5);
            pen.Follow(t, 0.7, 1.9, lasso.Tip);
            button.Opacity = During(t, 2.0, 3.6);
            finger.Tap(t, 3.1, StageWidth / 2, 124);
            ink.Element.Opacity = 1 - Ramp(t, 3.4, 3.7);
            typed.Opacity = Ramp(t, 3.6, 3.95);
        };
        return s;
    }
}
