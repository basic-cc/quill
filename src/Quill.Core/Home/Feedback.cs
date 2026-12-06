namespace Quill.Core.Home;

public enum FeedbackKind
{
    Bug,
    Idea,
    Other,
}

/// <summary>
/// Builds the feedback the Home page's Submit feedback widget sends. Quill has no server, so feedback goes out as a
/// pre-filled GitHub issue (opened in the browser for the person to review and submit) or as text to paste anywhere.
/// </summary>
public static class Feedback
{
    /// <summary>Browsers and GitHub cope with URLs up to about 8 KB; keep well under.</summary>
    public const int MaxUrlLength = 7000;

    public static string Prefix(FeedbackKind kind) => kind switch
    {
        FeedbackKind.Bug => "Bug",
        FeedbackKind.Idea => "Idea",
        _ => "Feedback",
    };

    public static string Title(FeedbackKind kind, string? summary)
    {
        var s = (summary ?? "").Trim().ReplaceLineEndings(" ");
        return $"[{Prefix(kind)}] " + (s.Length > 0 ? s : "Feedback from the app");
    }

    public static string Body(string? details, string? appInfo)
    {
        var body = (details ?? "").Trim();
        if (body.Length == 0) body = "_No details given._";
        if (!string.IsNullOrWhiteSpace(appInfo)) body += "\n\n---\n" + appInfo.Trim();
        return body + "\n\n_Sent from Quill's Home page._";
    }

    /// <summary>The same feedback as plain text, for the clipboard.</summary>
    public static string PlainText(string title, string body) => title + "\n\n" + body;

    /// <summary>
    /// A github.com "new issue" link with the title and body filled in. Long bodies are cut so the link still opens,
    /// with a note saying so.
    /// </summary>
    public static string IssueUrl(string repo, string title, string body)
    {
        var head = $"https://github.com/{repo}/issues/new?title={Uri.EscapeDataString(title)}&body=";
        var url = head + Uri.EscapeDataString(body);
        if (url.Length <= MaxUrlLength) return url;

        const string note = "\n\n_(Cut to fit in a link. Paste the rest from the clipboard.)_";
        int lo = 0, hi = body.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if ((head + Uri.EscapeDataString(body[..mid] + note)).Length <= MaxUrlLength) lo = mid;
            else hi = mid - 1;
        }
        // Don't cut a surrogate pair in half.
        if (lo > 0 && char.IsHighSurrogate(body[lo - 1])) lo--;
        return head + Uri.EscapeDataString(body[..lo] + note);
    }
}
