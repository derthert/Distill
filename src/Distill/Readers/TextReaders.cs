using System.Text;

namespace Distill.Readers;

internal static class TextReaders
{
    public static DistilledDocument ReadText(Stream stream)
    {
        var blocks = SplitParagraphs(ReadAll(stream))
            .Select(p => (Block)new Paragraph(p))
            .ToList();
        return new DistilledDocument(SourceFormat.Text, blocks);
    }

    /// <summary>Keeps the Markdown as is, but lifts headings out so chunking can follow them.</summary>
    public static DistilledDocument ReadMarkdown(Stream stream)
    {
        var blocks = new List<Block>();
        var body = new StringBuilder();
        string? fence = null;

        void FlushBody()
        {
            if (body.ToString().Trim() is { Length: > 0 } text) blocks.Add(new RawMarkdown(text));
            body.Clear();
        }

        foreach (var line in ReadAll(stream).Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                var marker = trimmed[..3];
                fence = fence == null ? marker : fence == marker ? null : fence;
            }

            if (fence == null && ParseHeading(trimmed) is { } heading)
            {
                FlushBody();
                blocks.Add(heading);
                continue;
            }
            body.Append(line).Append('\n');
        }

        FlushBody();
        return new DistilledDocument(SourceFormat.Markdown, blocks);
    }

    private static Heading? ParseHeading(string line)
    {
        int level = 0;
        while (level < line.Length && line[level] == '#') level++;
        if (level is 0 or > 6 || level >= line.Length || line[level] != ' ') return null;
        return new Heading(level, line[level..].Trim().TrimEnd('#').Trim());
    }

    internal static string ReadAll(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static IEnumerable<string> SplitParagraphs(string text)
    {
        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                if (lines.Count > 0) yield return string.Join(" ", lines);
                lines.Clear();
            }
            else
            {
                lines.Add(line.Trim());
            }
        }
        if (lines.Count > 0) yield return string.Join(" ", lines);
    }
}
