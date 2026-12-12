using System.Text;
using System.Text.RegularExpressions;

namespace Distill.Readers;

/// <summary>Builds inline Markdown (bold, italic, links) from formatted text spans.</summary>
internal static partial class Inline
{
    public sealed record Span(string Text, bool Bold = false, bool Italic = false, bool Raw = false);

    public static string Render(IEnumerable<Span> spans)
    {
        var sb = new StringBuilder();
        Span? open = null;
        var buffer = new StringBuilder();

        void Flush()
        {
            if (open == null) return;
            var marker = open.Raw ? "" : (open.Bold ? "**" : "") + (open.Italic ? "*" : "");
            sb.Append(Wrap(buffer.ToString(), marker));
            buffer.Clear();
        }

        foreach (var span in spans)
        {
            if (span.Text.Length == 0) continue;
            // Adjacent runs with the same formatting are merged, so "**a****b**" becomes "**ab**"
            if (open == null || span.Raw || open.Raw || span.Bold != open.Bold || span.Italic != open.Italic)
            {
                Flush();
                open = span;
            }
            buffer.Append(span.Text);
        }
        Flush();
        return sb.ToString();
    }

    public static string Wrap(string text, string marker)
    {
        if (marker.Length == 0 || text.Trim().Length == 0) return text;
        int start = text.Length - text.TrimStart().Length;
        int end = text.TrimEnd().Length;
        return text[..start] + marker + text[start..end] + marker + text[end..];
    }

    public static string Link(string text, string? url)
    {
        text = Normalize(text);
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith('#') || url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) return text;
        if (text.Length == 0) text = url;
        return $"[{text}]({url.Replace(" ", "%20").Replace(")", "%29")})";
    }

    public static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    /// <summary>Headings are already emphasized, so bold markers inside them are noise.</summary>
    public static string StripEmphasis(string text) => text.Replace("**", "");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
