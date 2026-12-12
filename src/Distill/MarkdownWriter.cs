using System.Text;

namespace Distill;

public static class MarkdownWriter
{
    /// <summary>Renders blocks as Markdown. With <paramref name="pageMarkers"/>, writes &lt;!-- page N --&gt; where each page starts.</summary>
    public static string Write(IEnumerable<Block> blocks, bool pageMarkers = false)
    {
        var sb = new StringBuilder();
        Block? previous = null;
        var counters = new Dictionary<int, int>();
        int? page = null;

        foreach (var block in blocks)
        {
            if (pageMarkers && block.Page is { } p && p != page)
            {
                if (sb.Length > 0) sb.Append("\n\n");
                sb.Append("<!-- page ").Append(p).Append(" -->");
                page = p;
                previous = null;
            }

            // Consecutive list items stay together; everything else gets a blank line
            bool listContinues = block is ListItem && previous is ListItem;
            if (sb.Length > 0) sb.Append(listContinues ? "\n" : "\n\n");
            if (block is not ListItem) counters.Clear();

            WriteBlock(sb, block, counters);
            previous = block;
        }

        return sb.Length == 0 ? "" : sb.Append('\n').ToString();
    }

    public static string Write(Block block) => Write(new[] { block });

    private static void WriteBlock(StringBuilder sb, Block block, Dictionary<int, int> counters)
    {
        switch (block)
        {
            case Heading h:
                sb.Append('#', Math.Clamp(h.Level, 1, 6)).Append(' ').Append(OneLine(h.Text));
                break;

            case Paragraph p:
                sb.Append(EscapeLineStart(p.Text.Trim()));
                break;

            case ListItem li:
                foreach (var deeper in counters.Keys.Where(k => k > li.Depth).ToList()) counters.Remove(deeper);
                sb.Append(' ', li.Depth * 2);
                if (li.Marker != null)
                {
                    sb.Append(li.Marker).Append(' ');
                }
                else if (li.Ordered)
                {
                    counters[li.Depth] = counters.GetValueOrDefault(li.Depth) + 1;
                    sb.Append(counters[li.Depth]).Append(". ");
                }
                else
                {
                    sb.Append("- ");
                }
                sb.Append(OneLine(li.Text));
                break;

            case Table t:
                WriteTable(sb, t);
                break;

            case CodeBlock c:
                var fence = c.Text.Contains("```") ? "~~~" : "```";
                sb.Append(fence).Append(c.Language).Append('\n').Append(c.Text.TrimEnd('\n')).Append('\n').Append(fence);
                break;

            case Quote q:
                sb.Append(string.Join("\n", q.Text.Trim().Split('\n').Select(l => "> " + l.TrimEnd())));
                break;

            case RawMarkdown raw:
                sb.Append(raw.Text.Trim());
                break;

            case Footnote note:
                sb.Append("[^").Append(note.Label).Append("]: ").Append(OneLine(note.Text));
                break;

            case Image image:
                var alt = OneLine(image.Alt).Replace("[", "\\[").Replace("]", "\\]");
                sb.Append(image.Source != null ? $"![{alt}]({image.Source.Replace(" ", "%20")})" : $"*[Image: {alt}]*");
                break;
        }
    }

    private static void WriteTable(StringBuilder sb, Table table)
    {
        int columns = table.ColumnCount;
        if (columns == 0) return;

        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            sb.Append('|');
            for (int c = 0; c < columns; c++)
                sb.Append(' ').Append(Cell(c < row.Count ? row[c] : "")).Append(" |");
            sb.Append('\n');

            if (r == 0)
            {
                sb.Append('|');
                for (int c = 0; c < columns; c++) sb.Append(" --- |");
                sb.Append('\n');
            }
        }
        sb.Length--;
    }

    private static string Cell(string text) => OneLine(text).Replace("|", "\\|");

    private static string OneLine(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string EscapeLineStart(string text)
    {
        // Text that merely looks like a heading or quote must not become one
        if (text.Length > 0 && text[0] is '#' or '>') return "\\" + text;
        return text;
    }
}
