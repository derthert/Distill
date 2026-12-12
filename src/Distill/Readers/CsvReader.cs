using System.Text;

namespace Distill.Readers;

internal static class CsvReader
{
    public static DistilledDocument Read(Stream stream)
    {
        var text = TextReaders.ReadAll(stream);
        var rows = Parse(text, DetectDelimiter(text));
        var blocks = rows.Count == 0 ? new List<Block>() : new List<Block> { new Table(rows) };
        return new DistilledDocument(SourceFormat.Csv, blocks);
    }

    private static char DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        return new[] { ',', ';', '\t', '|' }.MaxBy(d => firstLine.Count(c => c == d));
    }

    /// <summary>RFC 4180: quoted fields may hold delimiters, quotes ("") and line breaks.</summary>
    internal static List<IReadOnlyList<string>> Parse(string text, char delimiter)
    {
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == delimiter) { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\n') { row.Add(field.ToString()); field.Clear(); AddRow(rows, row); row = new List<string>(); }
            else field.Append(c);
        }

        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); AddRow(rows, row); }
        return rows;
    }

    private static void AddRow(List<IReadOnlyList<string>> rows, List<string> row)
    {
        if (row.Any(f => f.Trim().Length > 0)) rows.Add(row.Select(f => f.Trim()).ToList());
    }
}
