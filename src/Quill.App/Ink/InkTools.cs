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
    Pan,
}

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
    public float PenWidth { get; private set; } = 2.5f;
    public uint PenColor { get; private set; } = 0xFF000000;
    public float HighlighterWidth { get; private set; } = 14f;
    public uint HighlighterColor { get; private set; } = 0xFFFFE600;
    public ShapeKind Shape { get; private set; } = ShapeKind.Rectangle;

    /// <summary>Pen writes on top of typed text (annotation layer) instead of opening a drawing area. Off by default.</summary>
    public bool WriteOverText { get; private set; }

    /// <summary>Lets mouse and touch draw too (handy without a pen). Off by default: they scroll and select.</summary>
    public bool DrawWithMouseAndTouch { get; private set; }

    public static readonly uint[] PenPresets = { 0xFF000000, 0xFF1F5FE0, 0xFFE02020 };
    public static readonly uint[] HighlighterPresets = { 0xFFFFE600, 0xFF5BE35B, 0xFFFF7AD9 };

    public uint ActiveColor => Tool == InkTool.Highlighter ? HighlighterColor : PenColor;

    public void SetTool(InkTool tool) { Tool = tool; Save(); }
    public void SetPenStyle(StrokeTool style) { PenStyle = style; Tool = InkTool.Pen; Save(); }
    public void SetPenWidth(float w) { PenWidth = w; Save(); }
    public void SetHighlighterWidth(float w) { HighlighterWidth = w; Save(); }
    public void SetShape(ShapeKind s) { Shape = s; Tool = InkTool.Shape; Save(); }
    public void SetWriteOverText(bool v) { WriteOverText = v; Save(); }
    public void SetDrawWithMouseAndTouch(bool v) { DrawWithMouseAndTouch = v; Save(); }

    public void SetColor(uint argb)
    {
        if (Tool == InkTool.Highlighter) HighlighterColor = argb;
        else
        {
            PenColor = argb;
            if (Tool is InkTool.Eraser or InkTool.Lasso or InkTool.Pan) Tool = InkTool.Pen;
        }
        Save();
    }

    /// <summary>A new stroke with the current settings for the active tool.</summary>
    public Stroke NewStroke() => Tool switch
    {
        InkTool.Highlighter => new Stroke { Tool = StrokeTool.Highlighter, Color = HighlighterColor, Width = HighlighterWidth, Uniform = true },
        InkTool.Line or InkTool.Shape => new Stroke { Tool = StrokeTool.Pen, Color = PenColor, Width = Math.Max(1.5f, PenWidth * 0.9f), Uniform = true },
        _ => new Stroke { Tool = PenStyle, Color = PenColor, Width = PenWidth },
    };

    private void Load()
    {
        string? Get(string k) => _store.GetSetting("ink." + k);
        if (Enum.TryParse<InkTool>(Get("tool"), out var t) && t != InkTool.Pan) Tool = t;
        if (Enum.TryParse<StrokeTool>(Get("penStyle"), out var ps)) PenStyle = ps;
        if (float.TryParse(Get("penWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pw)) PenWidth = pw;
        if (uint.TryParse(Get("penColor"), out var pc)) PenColor = pc;
        if (float.TryParse(Get("hlWidth"), NumberStyles.Float, CultureInfo.InvariantCulture, out var hw)) HighlighterWidth = hw;
        if (uint.TryParse(Get("hlColor"), out var hc)) HighlighterColor = hc;
        if (Enum.TryParse<ShapeKind>(Get("shape"), out var sh)) Shape = sh;
        WriteOverText = Get("writeOverText") == "1";
        DrawWithMouseAndTouch = Get("mouseInk") == "1";
    }

    private void Save()
    {
        void Set(string k, string v) => _store.SetSetting("ink." + k, v);
        Set("tool", Tool.ToString());
        Set("penStyle", PenStyle.ToString());
        Set("penWidth", PenWidth.ToString(CultureInfo.InvariantCulture));
        Set("penColor", PenColor.ToString(CultureInfo.InvariantCulture));
        Set("hlWidth", HighlighterWidth.ToString(CultureInfo.InvariantCulture));
        Set("hlColor", HighlighterColor.ToString(CultureInfo.InvariantCulture));
        Set("shape", Shape.ToString());
        Set("writeOverText", WriteOverText ? "1" : "0");
        Set("mouseInk", DrawWithMouseAndTouch ? "1" : "0");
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
