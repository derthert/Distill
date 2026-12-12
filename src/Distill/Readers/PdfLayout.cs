using System.Text.RegularExpressions;
using UglyToad.PdfPig.Content;

namespace Distill.Readers;

/// <summary>A visual line of words, with its box and dominant font.</summary>
internal sealed class Line
{
    private Line(IReadOnlyList<Word> words)
    {
        Words = words;
        Text = string.Join(" ", words.Select(w => w.Text));
        Left = words.Min(w => w.BoundingBox.Left);
        Right = words.Max(w => w.BoundingBox.Right);
        Top = words.Max(w => w.BoundingBox.Top);
        Bottom = words.Min(w => w.BoundingBox.Bottom);

        var letters = words.SelectMany(w => w.Letters).Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
        var sizes = letters.Select(l => l.PointSize).Where(s => s > 1.01).OrderBy(s => s).ToList();
        Size = sizes.Count > 0 ? sizes[sizes.Count / 2] : Math.Max(1, Top - Bottom);
        Bold = letters.Count > 0 && letters.Count(l => IsBoldFont(l.FontName)) > letters.Count * 0.6;
        Chars = letters.Count;
    }

    public IReadOnlyList<Word> Words { get; }
    public string Text { get; }
    public double Left { get; }
    public double Right { get; }
    public double Top { get; }
    public double Bottom { get; }
    public double Size { get; }
    public bool Bold { get; }
    public int Chars { get; }
    public double Middle => (Top + Bottom) / 2;

    public static Line From(IEnumerable<Word> words) => new(words.OrderBy(w => w.BoundingBox.Left).ToList());

    /// <summary>Groups words that share a baseline into lines, top to bottom.</summary>
    public static List<Line> Group(IReadOnlyList<Word> words)
    {
        var lines = new List<Line>();
        var current = new List<Word>();
        double middle = 0, height = 0;

        foreach (var word in words.OrderByDescending(w => (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2))
        {
            var box = word.BoundingBox;
            double wordMiddle = (box.Top + box.Bottom) / 2;
            if (current.Count > 0 && Math.Abs(middle - wordMiddle) > Math.Max(1, Math.Min(height, box.Height) * 0.5))
            {
                lines.Add(From(current));
                current = new List<Word>();
            }
            if (current.Count == 0) { middle = wordMiddle; height = box.Height; }
            current.Add(word);
        }
        if (current.Count > 0) lines.Add(From(current));
        return lines;
    }

    private static bool IsBoldFont(string? font) =>
        font != null && (font.Contains("Bold", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Black", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Heavy", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Semibold", StringComparison.OrdinalIgnoreCase));
}

internal sealed record Bullet(bool Ordered);

/// <summary>Lines that form one paragraph, heading or list item.</summary>
internal sealed partial class TextGroup
{
    private TextGroup(List<Line> lines, int page, Bullet? bullet, double indent)
    {
        Lines = lines;
        Page = page;
        Bullet = bullet;
        Indent = indent;
    }

    public List<Line> Lines { get; }
    public int Page { get; }
    public Bullet? Bullet { get; }
    public double Indent { get; }
    public double Top => Lines.Max(l => l.Top);
    public double Size => Lines[0].Size;
    public bool Bold => Lines.All(l => l.Bold);

    public string Text
    {
        get
        {
            var text = Lines.Select(l => l.Text).Aggregate(PdfReader.JoinText);
            return Inline.Normalize(Bullet != null ? Marker().Replace(text, "", 1) : text);
        }
    }

    /// <summary>Splits a layout block into groups at font changes, bullets and paragraph breaks.</summary>
    public static IEnumerable<TextGroup> Split(List<Line> lines, int page)
    {
        if (lines.Count == 0) yield break;
        double left = lines.Min(l => l.Left);
        double right = lines.Max(l => l.Right);

        List<Line>? current = null;
        Bullet? bullet = null;
        double indent = 0;

        foreach (var line in lines)
        {
            var lineBullet = BulletOf(line.Text);
            bool breaks = current == null
                || lineBullet != null
                || Math.Abs(line.Size - current[^1].Size) > current[^1].Size * 0.12
                || (line.Bold != current[^1].Bold && Math.Min(line.Chars, current[^1].Chars) < 80)
                || (bullet != null && line.Left <= current[0].Left + line.Size * 0.3)
                || (bullet == null && EndsParagraph(current[^1], line, left, right));

            if (breaks)
            {
                if (current != null) yield return new TextGroup(current, page, bullet, indent);
                current = new List<Line>();
                bullet = lineBullet;
                indent = lineBullet != null && line.Left > left + line.Size ? 1 : 0;
            }
            current!.Add(line);
        }
        if (current != null) yield return new TextGroup(current, page, bullet, indent);
    }

    private static bool EndsParagraph(Line previous, Line next, double left, double right)
    {
        bool sentenceEnded = previous.Text.Length > 0 && ".!?:".Contains(previous.Text[^1]);
        bool shortLine = previous.Right < right - (right - left) * 0.25;
        bool indented = next.Left > left + next.Size;
        return sentenceEnded && (shortLine || indented);
    }

    private static Bullet? BulletOf(string text)
    {
        var match = Marker().Match(text);
        if (!match.Success) return null;
        return new Bullet(char.IsLetterOrDigit(match.Value.Trim()[0]) || match.Value.TrimStart()[0] == '(');
    }

    public static bool IsBulletGlyph(string text) => text.Length == 1 && BulletGlyphs.Contains(text[0]);

    private const string BulletGlyphs = "•◦▪▫●○■□‣⁃·";

    // Bullet glyphs may touch the text, and so may step numbers before a capital ("2.Open")
    [GeneratedRegex(@"^\s*([•◦▪▫●○■□‣⁃·]\s*|([*\-–]|\(?\d{1,3}[.)]|\(?[a-z][)])\s+|(\d{1,3}|[a-z])[.)](?=[A-Z]))")]
    private static partial Regex Marker();
}

/// <summary>Learns the body font size of a document and maps larger sizes to heading levels.</summary>
internal sealed class Typography
{
    private readonly double _body;
    private readonly List<double> _headingSizes;

    private Typography(double body, List<double> headingSizes)
    {
        _body = body;
        _headingSizes = headingSizes;
    }

    public static Typography From(IEnumerable<TextGroup> groups)
    {
        var list = groups.ToList();
        var body = list.SelectMany(g => g.Lines)
            .GroupBy(l => Math.Round(l.Size * 2) / 2)
            .OrderByDescending(g => g.Sum(l => l.Chars))
            .Select(g => g.Key)
            .FirstOrDefault(10);

        var headingSizes = list
            .Where(g => LooksLikeHeading(g) && g.Size >= body * 1.15)
            .Select(g => Math.Round(g.Size * 2) / 2)
            .Distinct()
            .OrderByDescending(s => s)
            .Take(4)
            .ToList();

        return new Typography(body, headingSizes);
    }

    public int? HeadingLevel(TextGroup group)
    {
        if (!LooksLikeHeading(group)) return null;

        var size = Math.Round(group.Size * 2) / 2;
        int index = _headingSizes.FindIndex(s => Math.Abs(s - size) < 0.6);
        if (index >= 0) return index + 1;
        if (size < _body * 1.15 && group.Bold && group.Lines.Count == 1 && group.Text.Length <= 80 && !group.Text.EndsWith('.'))
            return Math.Min(_headingSizes.Count + 1, 6);
        return null;
    }

    private static bool LooksLikeHeading(TextGroup group) =>
        group.Bullet == null && group.Lines.Count <= 3 && group.Text.Length is > 1 and <= 200 && group.Text.Any(char.IsLetter);
}

/// <summary>Finds tables drawn as aligned columns of text, with or without ruling lines.</summary>
internal static class TableDetector
{
    public sealed record Found(IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyCollection<Word> Words, double Top);

    private sealed record Segment(string Text, double Left, double Right)
    {
        public double Center => (Left + Right) / 2;
    }

    public static List<Found> Find(IReadOnlyList<Line> lines)
    {
        var tables = new List<Found>();
        var run = new List<(Line Line, List<Segment> Cells)>();

        void Close()
        {
            if (Build(run) is { } table) tables.Add(table);
            run.Clear();
        }

        foreach (var line in lines.OrderByDescending(l => l.Top))
        {
            var cells = Segments(line);
            if (cells.Count < 2) { Close(); continue; }

            if (run.Count > 0)
            {
                var last = run[^1].Line;
                if (last.Bottom - line.Top > Math.Max(last.Size, line.Size) * 2.2) Close();
            }
            run.Add((line, cells));
        }
        Close();
        return tables;
    }

    private static Found? Build(List<(Line Line, List<Segment> Cells)> run)
    {
        if (run.Count < 3) return null;

        // Two columns of prose also split into wide segments; tables hold short cells
        var lengths = run.SelectMany(r => r.Cells).Select(c => c.Text.Length).OrderBy(n => n).ToList();
        if (lengths[lengths.Count / 2] > 40) return null;

        // Bulleted text laid out in columns is a list, not a table
        var texts = run.SelectMany(r => r.Cells).Select(c => c.Text).ToList();
        if (texts.Count(t => TextGroup.IsBulletGlyph(t[..1])) > texts.Count / 2) return null;

        var columns = Columns(run.SelectMany(r => r.Cells));
        if (columns.Count < 2) return null;

        // Justified prose has wide gaps in some lines only, which yields far more columns than a typical row fills
        var perRow = run.Select(r => r.Cells.Count).OrderBy(n => n).ToList();
        if (columns.Count > 2 * perRow[perRow.Count / 2]) return null;

        // Wrapped cell text sits closer to the line above than separate rows do
        var gaps = run.Zip(run.Skip(1), (a, b) => a.Line.Bottom - b.Line.Top).ToList();
        double wrapLimit = gaps.Min() < gaps.Max() * 0.6 ? (gaps.Min() + gaps.Max()) / 2 : double.NegativeInfinity;

        var rows = new List<string[]>();
        for (int i = 0; i < run.Count; i++)
        {
            var cells = run[i].Cells;
            bool wrapped = i > 0 && gaps[i - 1] < wrapLimit;
            var row = new string[columns.Count];
            foreach (var cell in cells)
            {
                int c = columns.FindIndex(col => cell.Center >= col.Left && cell.Center <= col.Right);
                if (c < 0) c = columns.Select((col, k) => (d: Math.Abs(cell.Center - (col.Left + col.Right) / 2), k)).MinBy(x => x.d).k;
                row[c] = row[c] == null ? cell.Text : row[c] + " " + cell.Text;
            }

            // A row with an empty first column continues the cells of the row above
            if (rows.Count > 0 && (wrapped || (rows.Count > 1 && row[0] == null && row.Count(v => v != null) < columns.Count)))
            {
                for (int c = 0; c < row.Length; c++)
                    if (row[c] != null) rows[^1][c] = rows[^1][c] == null ? row[c] : PdfReader.JoinText(rows[^1][c], row[c]);
                continue;
            }
            rows.Add(row);
        }

        var result = rows.Select(r => (IReadOnlyList<string>)r.Select(v => v ?? "").ToList()).ToList();
        return new Found(result, run.SelectMany(r => r.Line.Words).ToList(), run[0].Line.Top);
    }

    /// <summary>Column bands are the x ranges that some cell covers; the gaps between them are empty in every row.</summary>
    private static List<(double Left, double Right)> Columns(IEnumerable<Segment> cells)
    {
        var bands = new List<(double Left, double Right)>();
        foreach (var cell in cells.OrderBy(c => c.Left))
        {
            if (bands.Count > 0 && cell.Left <= bands[^1].Right + 1)
                bands[^1] = (bands[^1].Left, Math.Max(bands[^1].Right, cell.Right));
            else
                bands.Add((cell.Left, cell.Right));
        }
        return bands;
    }

    private static List<Segment> Segments(Line line)
    {
        var segments = new List<Segment>();
        double gap = Math.Max(line.Size * 0.9, 4);
        Word? previous = null;
        var words = new List<Word>();

        foreach (var word in line.Words)
        {
            if (previous != null && word.BoundingBox.Left - previous.BoundingBox.Right > gap)
            {
                segments.Add(ToSegment(words));
                words = new List<Word>();
            }
            words.Add(word);
            previous = word;
        }
        if (words.Count > 0) segments.Add(ToSegment(words));
        return segments;
    }

    private static Segment ToSegment(List<Word> words) =>
        new(string.Join(" ", words.Select(w => w.Text)), words[0].BoundingBox.Left, words[^1].BoundingBox.Right);
}
