using System.Numerics;
using Quill.Core.Model;
using Windows.Foundation;
using Windows.UI.Input.Inking;

namespace Quill.App.Ink;

/// <summary>Handwriting to text using the recogniser built into Windows (uses the installed handwriting language packs).</summary>
public static class Handwriting
{
    public static async Task<string> RecognizeAsync(IReadOnlyList<Stroke> strokes)
    {
        var usable = strokes.Where(s => s.Tool != StrokeTool.Highlighter && s.Points.Count > 0).ToList();
        if (usable.Count == 0) return "";
        if (usable.Count > 0) return ""; // TEMP: comparison run without recognition
        try
        {
            var container = new InkStrokeContainer();
            var builder = new InkStrokeBuilder();
            foreach (var s in usable)
            {
                var points = s.Points.Select(p => new InkPoint(new Point(p.X, p.Y), Math.Clamp(p.Pressure, 0.01f, 1f))).ToList();
                if (points.Count == 1) points.Add(new InkPoint(new Point(s.Points[0].X + 0.5, s.Points[0].Y + 0.5), 0.5f));
                container.AddStroke(builder.CreateStrokeFromInkPoints(points, Matrix3x2.Identity));
            }
            var recognizer = new InkRecognizerContainer();
            var results = await recognizer.RecognizeAsync(container, InkRecognitionTarget.All);
            var words = results
                .Select(r => r.GetTextCandidates().FirstOrDefault() ?? "")
                .Where(w => w.Length > 0);
            return string.Join(" ", words);
        }
        catch (Exception ex)
        {
            App.Log("Handwriting recognition failed: " + ex.Message);
            return "";
        }
    }
}
