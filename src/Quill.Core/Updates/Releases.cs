using System.Text.Json;

namespace Quill.Core.Updates;

/// <summary>Reads GitHub's "latest release" answer and decides whether it is newer than the installed version.</summary>
public static class Releases
{
    public sealed record Release(string Version, string Url);

    /// <summary>
    /// The release in a response from api.github.com/repos/{repo}/releases/latest, or null if the JSON isn't one.
    /// Only a github.com page is accepted as the link, since Quill opens it in the browser.
    /// </summary>
    public static Release? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            if (ToVersion(tag) is null) return null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com") return null;
            return new Release(tag!.Trim().TrimStart('v', 'V'), uri.ToString());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="latest"/> is a higher version than <paramref name="installed"/>.</summary>
    public static bool IsNewer(string? latest, string? installed)
    {
        var a = ToVersion(latest);
        var b = ToVersion(installed);
        return a is not null && b is not null && a > b;
    }

    /// <summary>"v1.2.3", "1.2.3" or "1.2.3-beta" as 1.2.3; anything else is null.</summary>
    public static Version? ToVersion(string? s)
    {
        var v = (s ?? "").Trim().TrimStart('v', 'V');
        var dash = v.IndexOfAny(['-', '+']);
        if (dash >= 0) v = v[..dash];
        return v.Split('.').Length == 3 && Version.TryParse(v, out var version) ? version : null;
    }
}
