namespace Quill.Core.Home;

/// <summary>The order of the Home page's widgets, saved as a comma-separated list of widget keys.</summary>
public static class WidgetLayout
{
    /// <summary>
    /// The saved order with unknown keys dropped and any widget it doesn't mention (e.g. one added in an update)
    /// appended in its default position.
    /// </summary>
    /// <param name="renamed">Old keys mapped to the widget that replaced them (e.g. two widgets merged into one).</param>
    public static List<string> Resolve(string? saved, IReadOnlyList<string> defaults, IReadOnlyDictionary<string, string>? renamed = null)
    {
        var order = new List<string>();
        foreach (var raw in (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var key = renamed is not null && renamed.TryGetValue(raw, out var now) ? now : raw;
            if (defaults.Contains(key) && !order.Contains(key)) order.Add(key);
        }
        foreach (var key in defaults)
            if (!order.Contains(key)) order.Add(key);
        return order;
    }

    public static string Serialize(IEnumerable<string> order) => string.Join(",", order);
}
