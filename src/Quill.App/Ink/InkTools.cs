using System.Globalization;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.App.Ink;

public enum InkTool
{
    Pen,
    Highlighter,
    Eraser,
    Line,
    Shape,
    Lasso,
}

public enum LassoMode { Freeform, Rectangle }

/// <summary>What holding the pen's barrel button does while writing.</summary>
public enum PenButtonAction { StraightLine, Lasso }

public enum ToolbarDock { Top, Bottom, Left, Right }

/// <summary>Current toolbar state. Persisted in the settings table so it survives restarts.</summary>
public sealed class InkToolState
{
    private readonly NotebookStore _store;

    public InkToolState(NotebookStore store)
    {
        _store = store;
        Load();
    }

    public event Action? Changed;

    public InkTool Tool { get; private set; } = InkTool.Pen;
    public StrokeTool PenStyle { get; private set; } = StrokeTool.Pen;
    /// <summary>Three editable size presets per tool; the active width is the selected preset.</summary>
    public float[] PenSizes { get; } = (float[])DefaultPenSizes.Clone();
    public float[] HighlighterSizes { get; } = (float[])DefaultHighlighterSizes.Clone();
    public float[] EraserSizes { get; } = (float[])DefaultEraserSizes.Clone();
    public int PenSizeIndex { get; private set; } = 1;
    public int HighlighterSizeIndex { get; private set; } = 1;
    public int EraserSizeIndex { get; private set; } = 1;
    public float PenWidth => PenSizes[PenSizeIndex];
    /// <summary>Eraser radius in page units.</summary>
    public float EraserWidth => EraserSizes[EraserSizeIndex];

    public static readonly float[] DefaultPenSizes = { 1.5f, 2.5f, 5f };
    public static readonly float[] DefaultHighlighterSizes = { 8f, 14f, 24f };
    public static readonly float[] DefaultEraserSizes = { 4f, 10f, 24f };
    public uint PenColor { get; private set; } = 0xFF000000;
    public float HighlighterWidth => HighlighterSizes[HighlighterSizeIndex];
    public uint HighlighterColor { get; private set; } = 0xFFFFE600;
    public ShapeKind Shape { get; private set; } = ShapeKind.Rectangle;
    public LassoMode LassoMode { get; private set; } = LassoMode.Freeform;

    /// <summary>The tool to go back to when the eraser is swapped out (double-press of the pen button).</summary>
    public InkTool PreviousTool { get; private set; } = InkTool.Pen;

    /// <summary>Pen writes on top of typed text (annotation layer) instead of opening a drawing area. Off by default.</summary>
    public bool WriteOverText { get; private set; }

    /// <summary>Lets mouse and touch draw too (handy without a pen). Off by default: they scroll and select.</summary>
    public bool DrawWithMouseAndTouch { get; private set; }

    public PenButtonAction PenButton { get; private set; } = PenButtonAction.StraightLine;

    /// <summary>Double-pressing the pen's barrel button (while hovering) swaps between the eraser and the last tool.</summary>
    public bool DoublePressSwapsEraser { get; private set; } = true;

    public ToolbarDock ToolbarDock { get; private set; } = ToolbarDock.Top;

    /// <summary>The floating toolbar shrinks to a preview of the current tool while you write.</summary>
    public bool ToolbarAutoCollapse { get; private set; }

    /// <summary>Space (DIPs) kept below the last stroke when a drawing area is trimmed.</summary>
    public float TrimMargin { get; private set; } = 48;

    public static readonly uint[] DefaultPenPresets = { 0xFF000000, 0xFF1F5FE0, 0xFFE02020 };
    public static readonly uint[] DefaultHighlighterPresets = { 0xFFFFE600, 0xFF5BE35B, 0xFFFF7AD9 };

    /// <summary>The three pen colours on the toolbar (each can be changed by tapping it again).</summary>
    public uint[] PenPresets { get; } = (uint[])DefaultPenPresets.Clone();
    public uint[] HighlighterPresets { get; } = (uint[])DefaultHighlighterPresets.Clone();

    /// <summary>Border + fill pairs for the shape tool (fills are translucent).</summary>
    public static readonly (uint Border, uint Fill)[] DefaultShapePresets =
    {
        (0xFF000000, 0x40808080), // black border, translucent grey
        (0xFF1F5FE0, 0x401F5FE0), // blue border, translucent blue
        (0xFFE02020, 0x40F0A020), // red border, translucent amber
    };

    public (uint Border, uint Fill)[] ShapePresets { get; } = ((uint, uint)[])DefaultShapePresets.Clone();
    public uint ShapeBorder { get; private set; } = DefaultShapePresets[0].Border;
    public uint ShapeFill { get; private set; } = DefaultShapePresets[0].Fill;

    /// <summary>Shape border weight range for the slider in the shape colour editor.</summary>
    public const float MinShapeWidth = 0.5f, MaxShapeWidth = 12f;
    private float? _shapeWidth;
    /// <summary>Border weight for new shapes; follows the pen size until it is set with the slider.</summary>
    public float ShapeWidth => _shapeWidth ?? Math.Max(1.5f, PenWidth * 0.9f);

    public uint[] ActivePresets => Tool == InkTool.Highlighter ? HighlighterPresets : PenPresets;
    public uint ActiveColor => Tool == InkTool.Highlighter ? HighlighterColor : PenColor;

    public void SetShapeColors(uint border, uint fill)
    {
        ShapeBorder = border;
        ShapeFill = fill;
        if (Tool != InkTool.Shape) SetTool(InkTool.Shape);
        else Save();
    }

    /// <summary>Replaces one of the three shape colour pairs and selects it.</summary>
    public void SetShapePreset(int index, uint border, uint fill)
    {
        if (index < 0 || index >= ShapePresets.Length) return;
        ShapePresets[index] = (border, fill);
        SetShapeColors(border, fill);
    }

    /// <summary>Replaces one shape colour pair and the border weight, and selects it.</summary>
    public void SetShapePreset(int index, uint border, uint fill, float width)
    {
        _shapeWidth = Math.Clamp(width, MinShapeWidth, MaxShapeWidth);
        SetShapePreset(index, border, fill);
    }

    public void SetTool(InkTool tool)
    {
        if (tool != Tool && Tool is not InkTool.Eraser) PreviousTool = Tool;
        Tool = tool;
        Save();
    }

    /// <summary>Eraser ⇄ last tool (Apple Pencil style double-tap).</summary>
    public void SwapEraser() => SetTool(Tool == InkTool.Eraser ? PreviousTool : InkTool.Eraser);

    public void SetPenStyle(StrokeTool style) { PenStyle = style; SetTool(InkTool.Pen); }
    public void SelectPenSize(int i) { PenSizeIndex = Math.Clamp(i, 0, 2); Save(); }
    public void SelectHighlighterSize(int i) { HighlighterSizeIndex = Math.Clamp(i, 0, 2); Save(); }
    public void SelectEraserSize(int i) { EraserSizeIndex = Math.Clamp(i, 0, 2); Save(); }
    /// <summary>Changes the selected preset's size.</summary>
    public void SetPenWidth(float w) { PenSizes[PenSizeIndex] = w; Save(); }
    public void SetHighlighterWidth(float w) { HighlighterSizes[HighlighterSizeIndex] = w; Save(); }
    public void SetEraserWidth(float w) { EraserSizes[EraserSizeIndex] = w; Save(); }
    public void SetShape(ShapeKind s) { Shape = s; SetTool(InkTool.Shape); }
    public void SetLassoMode(LassoMode m) { LassoMode = m; SetTool(InkTool.Lasso); }
    public void SetWriteOverText(bool v) { WriteOverText = v; Save(); }
    public void SetDrawWithMouseAndTouch(bool v) { DrawWithMouseAndTouch = v; Save(); }
    public void SetPenButton(PenButtonAction a) { PenButton = a; Save(); }
    public void SetDoublePressSwapsEraser(bool v) { DoublePressSwapsEraser = v; Save(); }
    public void SetToolbarDock(ToolbarDock d) { ToolbarDock = d; Save(); }
    public void SetToolbarAutoCollapse(bool v) { ToolbarAutoCollapse = v; Save(); }
    public void SetTrimMargin(float v) { TrimMargin = v; Save(); }

    public void SetColor(uint argb)
    {
        if (Tool == InkTool.Highlighter) HighlighterColor = argb;
        else
        {
            PenColor = argb;
            if (Tool is InkTool.Eraser or InkTool.Lasso) Tool = InkTool.Pen;
        }
        Save();
    }

    /// <summary>Replaces one of the three colour presets for the active tool and selects it.</summary>
    public void SetPreset(int index, uint argb)
    {
        var presets = ActivePresets;
        if (index < 0 || index >= presets.Length) return;
        presets[index] = argb;
        SetColor(argb);
    }

    /// <summary>A new stroke with the current settings for the active tool.</summary>
    public Stroke NewStroke() => Tool switch
    {
        InkTool.Highlighter => new Stroke { Tool = StrokeTool.Highlighter, Color = HighlighterColor, Width = HighlighterWidth, Uniform = true },
        InkTool.Shape => new Stroke { Tool = StrokeTool.Pen, Color = ShapeBorder, Fill = Shape == ShapeKind.Arrow ? 0 : ShapeFill, Width = ShapeWidth, Uniform = true },
        InkTool.Line => new Stroke { Tool = StrokeTool.Pen, Color = PenColor, Width = Math.Max(1.5f, PenWidth * 0.9f), Uniform = true },
        _ => new Stroke { Tool = PenStyle, Color = PenColor, Width = PenWidth },
    };

    private void Load()
    {
        string? Get(string k) => _store.GetSetting("ink." + k);
        if (Enum.TryParse<InkTool>(Get("tool"), out var t)) Tool = t;
        if (Enum.TryParse<StrokeTool>(Get("penStyle"), out var ps)) PenStyle = ps;
        LoadSizes(Get("penSizes"), PenSizes);
        LoadSizes(Get("hlSizes"), HighlighterSizes);
        LoadSizes(Get("eraserSizes"), EraserSizes);
        if (int.TryParse(Get("penSize"), out var psi)) PenSizeIndex = Math.Clamp(psi, 0, 2);
        if (int.TryParse(Get("hlSize"), out var hsi)) HighlighterSizeIndex = Math.Clamp(hsi, 0, 2);
        if (int.TryParse(Get("eraserSize"), out var esi)) EraserSizeIndex = Math.Clamp(esi, 0, 2);
        // Older versions stored one free width: keep it as the middle preset.
        if (Get("penSizes") is null && float.TryParse(Get("penWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pw)) PenSizes[1] = pw;
        if (Get("hlSizes") is null && float.TryParse(Get("hlWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var hw)) HighlighterSizes[1] = hw;
        if (uint.TryParse(Get("penColor"), out var pc)) PenColor = pc;
        if (uint.TryParse(Get("hlColor"), out var hc)) HighlighterColor = hc;
        if (Enum.TryParse<ShapeKind>(Get("shape"), out var sh)) Shape = sh;
        if (Enum.TryParse<LassoMode>(Get("lassoMode"), out var lm)) LassoMode = lm;
        if (Enum.TryParse<PenButtonAction>(Get("penButton"), out var pb)) PenButton = pb;
        if (Enum.TryParse<ToolbarDock>(Get("toolbarDock"), out var td)) ToolbarDock = td;
        if (float.TryParse(Get("trimMargin"), NumberStyles.Float, CultureInfo.InvariantCulture, out var tm)) TrimMargin = tm;
        LoadPresets(Get("penPresets"), PenPresets);
        if (Get("shapePresets") is { Length: > 0 } sp)
        {
            var pairs = sp.Split(',');
            for (int i = 0; i < ShapePresets.Length && i < pairs.Length; i++)
            {
                var bf = pairs[i].Split(':');
                if (bf.Length == 2 && uint.TryParse(bf[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)
                    && uint.TryParse(bf[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f))
                    ShapePresets[i] = (b, f);
            }
        }
        if (uint.TryParse(Get("shapeBorder"), out var sb)) ShapeBorder = sb;
        if (uint.TryParse(Get("shapeFill"), out var sf)) ShapeFill = sf;
        if (float.TryParse(Get("shapeWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var sw) && sw > 0)
            _shapeWidth = Math.Clamp(sw, MinShapeWidth, MaxShapeWidth);
        LoadPresets(Get("hlPresets"), HighlighterPresets);
        WriteOverText = Get("writeOverText") == "1";
        DrawWithMouseAndTouch = Get("mouseInk") == "1";
        DoublePressSwapsEraser = Get("doublePressEraser") != "0";
        ToolbarAutoCollapse = Get("toolbarAutoCollapse") == "1";
    }

    private static void LoadSizes(string? value, float[] into)
    {
        if (string.IsNullOrEmpty(value)) return;
        var parts = value.Split(',');
        for (int i = 0; i < into.Length && i < parts.Length; i++)
            if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w > 0) into[i] = w;
    }

    private static string JoinSizes(float[] sizes) => string.Join(",", sizes.Select(w => w.ToString(CultureInfo.InvariantCulture)));

    private static void LoadPresets(string? value, uint[] into)
    {
        if (string.IsNullOrEmpty(value)) return;
        var parts = value.Split(',');
        for (int i = 0; i < into.Length && i < parts.Length; i++)
            if (uint.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)) into[i] = c;
    }

    private readonly Dictionary<string, string> _written = new();

    private void Save()
    {
        void Set(string k, string v)
        {
            if (_written.TryGetValue(k, out var old) && old == v) return; // only write what changed
            _written[k] = v;
            _store.SetSetting("ink." + k, v);
        }
        Set("tool", Tool.ToString());
        Set("penStyle", PenStyle.ToString());
        Set("penSizes", JoinSizes(PenSizes));
        Set("hlSizes", JoinSizes(HighlighterSizes));
        Set("eraserSizes", JoinSizes(EraserSizes));
        Set("penSize", PenSizeIndex.ToString(CultureInfo.InvariantCulture));
        Set("hlSize", HighlighterSizeIndex.ToString(CultureInfo.InvariantCulture));
        Set("eraserSize", EraserSizeIndex.ToString(CultureInfo.InvariantCulture));
        Set("penColor", PenColor.ToString(CultureInfo.InvariantCulture));
        Set("hlColor", HighlighterColor.ToString(CultureInfo.InvariantCulture));
        Set("shape", Shape.ToString());
        Set("lassoMode", LassoMode.ToString());
        Set("penButton", PenButton.ToString());
        Set("toolbarDock", ToolbarDock.ToString());
        Set("trimMargin", TrimMargin.ToString(CultureInfo.InvariantCulture));
        Set("penPresets", string.Join(",", PenPresets.Select(c => c.ToString(CultureInfo.InvariantCulture))));
        Set("shapePresets", string.Join(",", ShapePresets.Select(p => p.Border.ToString(CultureInfo.InvariantCulture) + ":" + p.Fill.ToString(CultureInfo.InvariantCulture))));
        Set("shapeBorder", ShapeBorder.ToString(CultureInfo.InvariantCulture));
        Set("shapeFill", ShapeFill.ToString(CultureInfo.InvariantCulture));
        if (_shapeWidth is { } shapeWidth) Set("shapeWidth", shapeWidth.ToString(CultureInfo.InvariantCulture));
        Set("hlPresets", string.Join(",", HighlighterPresets.Select(c => c.ToString(CultureInfo.InvariantCulture))));
        Set("writeOverText", WriteOverText ? "1" : "0");
        Set("mouseInk", DrawWithMouseAndTouch ? "1" : "0");
        Set("doublePressEraser", DoublePressSwapsEraser ? "1" : "0");
        Set("toolbarAutoCollapse", ToolbarAutoCollapse ? "1" : "0");
        Changed?.Invoke();
    }
}

/// <summary>Simple undo/redo of ink actions (each action knows how to undo and redo itself).</summary>
public sealed class UndoStack
{
    private readonly Stack<(Action Undo, Action Redo)> _undo = new();
    private readonly Stack<(Action Undo, Action Redo)> _redo = new();

    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Records an action that has already been applied.</summary>
    public void Push(Action undo, Action redo)
    {
        _undo.Push((undo, redo));
        _redo.Clear();
        if (_undo.Count > 500)
        {
            var keep = _undo.Take(400).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var a = _undo.Pop();
        a.Undo();
        _redo.Push(a);
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var a = _redo.Pop();
        a.Redo();
        _undo.Push(a);
        Changed?.Invoke();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke();
    }
}
