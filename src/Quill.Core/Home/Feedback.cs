using System.Text.RegularExpressions;

namespace Quill.Core.Home;

public enum FeedbackKind
{
    Bug,
    Idea,
    Other,
}

/// <summary>
/// Builds the feedback the Home page's Submit feedback widget sends. Quill has no server of its own: feedback is posted
/// to a Formspree form, which emails it to the developer. The destination address lives only in the Formspree account,
/// never in the app or the repo; the app only knows the form's id (set at build time, see <c>QUILL_FEEDBACK_FORM_ID</c>).
/// </summary>
public static partial class Feedback
{
    public const string Endpoint = "https://formspree.io/f/";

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
        if (body.Length == 0) body = "(No details given.)";
        if (!string.IsNullOrWhiteSpace(appInfo)) body += "\n\n---\n" + appInfo.Trim();
        return body;
    }

    /// <summary>The same feedback as plain text, for the clipboard.</summary>
    public static string PlainText(string title, string body) => title + "\n\n" + body;

    /// <summary>A form id as Formspree gives it (letters and digits), so a bad build setting can't point the request elsewhere.</summary>
    public static bool IsValidFormId(string? id) => !string.IsNullOrWhiteSpace(id) && FormIdPattern().IsMatch(id);

    public static string FormUrl(string formId) => Endpoint + formId;

    /// <summary>A plausible email address: something@something.something, no spaces.</summary>
    public static bool IsValidEmail(string? email) => !string.IsNullOrWhiteSpace(email) && EmailPattern().IsMatch(email.Trim());

    /// <summary>
    /// The fields posted to the form. <c>_subject</c> becomes the email's subject; <c>email</c> (only when the person
    /// asked to be contacted) becomes its reply-to, so replying to the email answers them.
    /// </summary>
    public static Dictionary<string, string> FormFields(FeedbackKind kind, string? summary, string? details, string? appInfo, string? contactEmail)
    {
        var fields = new Dictionary<string, string>
        {
            ["_subject"] = "Quill " + Title(kind, summary),
            ["kind"] = Prefix(kind),
            ["summary"] = (summary ?? "").Trim(),
            ["message"] = Body(details, appInfo),
        };
        if (IsValidEmail(contactEmail)) fields["email"] = contactEmail!.Trim();
        else fields["contact"] = "Didn't ask for a reply";
        return fields;
    }

    [GeneratedRegex("^[A-Za-z0-9]{4,32}$")]
    private static partial Regex FormIdPattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();
}
