namespace Quill.Core.Text;

public static class Links
{
    /// <summary>
    /// The web or email address a link in a note opens. A bare "example.com" gets https://. Anything else (file:,
    /// network paths, app protocols) returns null, since a page or imported Markdown file can come from anyone.
    /// </summary>
    public static Uri? ToOpenableUri(string? link)
    {
        var s = (link ?? "").Trim();
        if (s.Length == 0) return null;
        if (!s.Contains("://") && !s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "http" or "https" or "mailto" ? uri : null;
    }
}
