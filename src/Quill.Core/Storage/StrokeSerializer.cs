using System.Globalization;
using System.Text;
using System.Text.Json;
using Quill.Core.Model;

namespace Quill.Core.Storage;

/// <summary>
/// Compact JSON for strokes: [{"c":4278190080,"w":2.5,"t":0,"u":false,"p":[x,y,pressure, x,y,pressure, ...]}].
/// Coordinates are rounded to 0.01 DIP and pressure to 0.001 to keep page files small.
/// </summary>
public static class StrokeSerializer
{
    public static string Serialize(IReadOnlyList<Stroke> strokes)
    {
        if (strokes.Count == 0) return "[]";
        var sb = new StringBuilder(strokes.Count * 256);
        sb.Append('[');
        for (int i = 0; i < strokes.Count; i++)
        {
            var s = strokes[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"c\":").Append(s.Color.ToString(CultureInfo.InvariantCulture))
              .Append(",\"w\":").Append(F(s.Width, 2))
              .Append(",\"t\":").Append((int)s.Tool)
              .Append(",\"u\":").Append(s.Uniform ? "true" : "false");
            if (s.Fill != 0) sb.Append(",\"f\":").Append(s.Fill.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"p\":[");
            for (int j = 0; j < s.Points.Count; j++)
            {
                var p = s.Points[j];
                if (j > 0) sb.Append(',');
                sb.Append(F(p.X, 2)).Append(',').Append(F(p.Y, 2)).Append(',').Append(F(p.Pressure, 3));
            }
            sb.Append("]}");
        }
        sb.Append(']');
        return sb.ToString();
    }

    public static List<Stroke> Deserialize(string? json)
    {
        var list = new List<Stroke>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        using var doc = JsonDocument.Parse(json);
        return Deserialize(doc.RootElement);
    }

    public static List<Stroke> Deserialize(JsonElement array)
    {
        var list = new List<Stroke>();
        if (array.ValueKind != JsonValueKind.Array) return list;
        foreach (var el in array.EnumerateArray())
        {
            var s = new Stroke
            {
                Color = el.TryGetProperty("c", out var c) ? c.GetUInt32() : 0xFF000000,
                Width = el.TryGetProperty("w", out var w) ? w.GetSingle() : 2.5f,
                Tool = el.TryGetProperty("t", out var t) ? (StrokeTool)t.GetInt32() : StrokeTool.Pen,
                Uniform = el.TryGetProperty("u", out var u) && u.GetBoolean(),
                Fill = el.TryGetProperty("f", out var f) ? f.GetUInt32() : 0,
            };
            if (el.TryGetProperty("p", out var pts))
            {
                var arr = pts.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                for (int i = 0; i + 2 < arr.Length; i += 3)
                    s.Points.Add(new StrokePoint(arr[i], arr[i + 1], arr[i + 2]));
            }
            list.Add(s);
        }
        return list;
    }

    private static string F(float v, int decimals) =>
        Math.Round(v, decimals).ToString(CultureInfo.InvariantCulture);
}
