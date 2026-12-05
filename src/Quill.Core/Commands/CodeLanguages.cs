namespace Quill.Core.Commands;

/// <summary>A language offered for code blocks. <see cref="Id"/> is what goes after ``` in Markdown.</summary>
public sealed record CodeLanguage(string Id, string Name, params string[] Aliases);

public static class CodeLanguages
{
    public static IReadOnlyList<CodeLanguage> All { get; } = new CodeLanguage[]
    {
        new("", "Plain text", "text", "txt", "plain", "plaintext"),
        new("bash", "Bash", "sh", "shell", "zsh"),
        new("c", "C", "h"),
        new("cpp", "C++", "c++", "cc", "cxx", "hpp"),
        new("csharp", "C#", "cs", "c#"),
        new("css", "CSS"),
        new("go", "Go", "golang"),
        new("html", "HTML", "htm", "xhtml"),
        new("java", "Java"),
        new("javascript", "JavaScript", "js", "jsx", "node"),
        new("json", "JSON", "jsonc"),
        new("kotlin", "Kotlin", "kt"),
        new("latex", "LaTeX", "tex"),
        new("markdown", "Markdown", "md"),
        new("matlab", "MATLAB", "m"),
        new("php", "PHP"),
        new("powershell", "PowerShell", "ps1", "pwsh", "ps"),
        new("python", "Python", "py", "python3"),
        new("r", "R"),
        new("ruby", "Ruby", "rb"),
        new("rust", "Rust", "rs"),
        new("sql", "SQL", "sqlite", "postgres", "mysql"),
        new("swift", "Swift"),
        new("typescript", "TypeScript", "ts", "tsx"),
        new("xml", "XML", "xaml", "svg"),
        new("yaml", "YAML", "yml"),
    };

    /// <summary>
    /// Normalises a Markdown fence info string ("py", "C#", "python {.class}") to a language id. Unknown languages
    /// are kept as typed (lower-case, first word); empty means plain text.
    /// </summary>
    public static string Normalize(string? info)
    {
        var word = (info ?? "").Trim().Split(' ', '\t', '{')[0].Trim().ToLowerInvariant();
        if (word.Length == 0) return "";
        foreach (var l in All)
            if (l.Id == word || l.Aliases.Contains(word) || l.Name.Equals(word, StringComparison.OrdinalIgnoreCase)) return l.Id;
        return word;
    }

    /// <summary>Display name for a language id (the id itself for languages not in the list).</summary>
    public static string NameOf(string? id) =>
        All.FirstOrDefault(l => l.Id == (id ?? ""))?.Name ?? id ?? "Plain text";
}
