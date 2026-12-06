using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using Quill.Core.Home;

namespace Quill.App.Services;

/// <summary>
/// Sends Home page feedback to the developer's inbox through a Formspree form. The form id is baked in at build time
/// from the <c>QUILL_FEEDBACK_FORM_ID</c> environment variable (a GitHub Actions secret in CI); the email address it
/// delivers to is only in the Formspree account. Builds without the id (e.g. local developer builds) can't send.
/// </summary>
public static class FeedbackSender
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string? FormId { get; } = typeof(FeedbackSender).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "FeedbackFormId")?.Value is { } id && Feedback.IsValidFormId(id) ? id : null;

    public static bool IsConfigured => FormId is not null;

    /// <summary>Posts the fields. Returns null on success, otherwise a short reason to show.</summary>
    public static async Task<string?> SendAsync(IReadOnlyDictionary<string, string> fields)
    {
        if (FormId is null) return "Sending isn't set up in this build.";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Feedback.FormUrl(FormId)) { Content = JsonContent.Create(fields) };
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await Http.SendAsync(req);
            if (resp.IsSuccessStatusCode) return null;
            var detail = await resp.Content.ReadAsStringAsync();
            App.Log($"Feedback send failed: {(int)resp.StatusCode} {detail}");
            return (int)resp.StatusCode == 429 ? "Too much feedback this month. Please try again later." : $"The server said {(int)resp.StatusCode}.";
        }
        catch (TaskCanceledException) { return "It timed out. Check your internet connection."; }
        catch (HttpRequestException ex) { return "Couldn't reach the server. Check your internet connection. (" + ex.Message + ")"; }
    }
}
