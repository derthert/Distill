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
        double middle = 0, height = 0, baseline = 0;

        foreach (var word in words.OrderByDescending(w => (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2))
        {
            var box = word.BoundingBox;
            double wordMiddle = (box.Top + box.Bottom) / 2;
            double wordBaseline = word.Letters[0].StartBaseLine.Y;
            // Short glyphs such as dashes sit low in the line, so a shared baseline also counts
            bool sameLine = Math.Abs(middle - wordMiddle) <= Math.Max(1, Math.Min(height, box.Height) * 0.5)
                || Math.Abs(baseline - wordBaseline) <= Math.Max(0.5, height * 0.1);
            if (current.Count > 0 && !sameLine)
            {
                lines.Add(From(current));
                current = new List<Word>();
            }
            if (current.Count == 0) { middle = wordMiddle; height = box.Height; baseline = wordBaseline; }
            current.Add(word);
        }
        if (current.Count > 0) lines.Add(From(current));
        return lines;
    }

    public static bool IsBoldFont(string? font) =>
        font != null && (font.Contains("Bold", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Black", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Heavy", StringComparison.OrdinalIgnoreCase)
            || font.Contains("Semibold", StringComparison.OrdinalIgnoreCase));
}

internal sealed record Bullet(bool Ordered);

/// <summary>Lines that form one paragraph, heading or list item.</summary>
internal sealed partial class TextGroup
{
    private TextGroup(List<Line> lines, int page, Bullet? bullet, double indent, bool centered)
    {
        Lines = lines;
        Page = page;
        Bullet = bullet;
        Indent = indent;
        Centered = centered;
    }

    public List<Line> Lines { get; }
    public int Page { get; }
    public Bullet? Bullet { get; }
    public double Indent { get; }
    public double Top => Lines.Max(l => l.Top);
    public double Size => Lines[0].Size;
    public bool Bold => Lines.All(l => l.Bold);

    /// <summary>Set in the middle of the page with room on both sides, like a title.</summary>
    public bool Centered { get; }

    /// <summary>The list label as printed, such as "a)", "12." or "(3)"; null for bullets.</summary>
    public string? MarkerText
    {
        get
        {
            if (Bullet is not { Ordered: true }) return null;
            var value = Marker().Match(Lines[0].Text).Value.Trim();
            return value.Length > 0 && value.Length <= 6 ? value : null;
        }
    }

    /// <summary>A bold label that opens a paragraph and carries a number, such as "Madde 12 –" or "Article 5.".</summary>
    public string? RunInHeading
    {
        get
        {
            var words = Lines[0].Words;
            int bold = 0;
            while (bold < words.Count && IsBold(words[bold])) bold++;
            if (bold == 0 || (bold == words.Count && Lines.Count == 1)) return null;

            // "Madde 116 – (Değişik: ...)": the label ends at the first dash, which may be set in the regular font
            // The dash may also touch the next word: "Madde 94 –1."
            int dash = words.Take(Math.Min(bold + 1, 9)).ToList().FindIndex(w => w.Text == "-" || w.Text[0] is '–' or '\u2014');
            if (dash < 1 && bold > 9) return null;
            var lead = dash >= 1
                ? string.Join(" ", words.Take(dash).Select(w => w.Text)) + " –"
                : string.Join(" ", words.Take(bold).Select(w => w.Text));
            return Label(lead, requireEnd: true);
        }
    }

    /// <summary>"Madde 5 /A –" becomes "Madde 5/A"; null unless the text is a short label with a number.</summary>
    public static string? Label(string lead, bool requireEnd)
    {
        lead = NoteReference().Replace(lead, "");
        if (!lead.Any(char.IsDigit) || !lead.Any(char.IsLetter) || lead.Split(' ').Length > 8) return null;
        if (requireEnd && !RunInEnd().IsMatch(lead)) return null;
        return Slash().Replace(RunInEnd().Replace(lead, ""), "$1/$2").Trim();
    }

    [GeneratedRegex(@"\[\^[^\]]+\]")]
    private static partial Regex NoteReference();

    private static bool IsBold(Word word)
    {
        var letters = word.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value) && !l.Value.StartsWith("[^")).ToList();
        return letters.Count > 0 && letters.Count(l => Line.IsBoldFont(l.FontName)) > letters.Count * 0.6;
    }

    [GeneratedRegex(@"\s*[–\u2014\-.:]\s*$")]
    private static partial Regex RunInEnd();

    [GeneratedRegex(@"(\d)\s+/\s*([A-ZÇĞİÖŞÜ])")]
    private static partial Regex Slash();

    public string Text
    {
        get
        {
            var text = Lines.Select(l => l.Text).Aggregate(PdfReader.JoinText);
            return Inline.Normalize(Bullet != null ? Marker().Replace(text, "", 1) : text);
        }
    }

    /// <summary>Splits a layout block into groups at font changes, bullets and paragraph breaks.</summary>
    /// <param name="lines">The lines of one layout block, top to bottom.</param>
    /// <param name="page">Page number.</param>
    /// <param name="pageLeft">Left edge of the text on the page.</param>
    /// <param name="pageRight">Right edge of the text on the page.</param>
    public static IEnumerable<TextGroup> Split(List<Line> lines, int page, double pageLeft, double pageRight)
    {
        if (lines.Count == 0) yield break;
        double left = lines.Min(l => l.Left);
        double right = lines.Max(l => l.Right);

        bool IsCentered(double gl, double gr, double size) =>
            gl - pageLeft > size * 2 && pageRight - gr > size * 2 && Math.Abs((gl - pageLeft) - (pageRight - gr)) < size * 2.5;

        TextGroup Make(List<Line> group, Bullet? b, double ind) =>
            new(group, page, b, ind, IsCentered(group.Min(l => l.Left), group.Max(l => l.Right), group[0].Size));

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
                || (line.Bold && current[^1].Bold && current[^1].Right < right - (right - left) * 0.3
                    && !IsCentered(current[^1].Left, current[^1].Right, current[^1].Size))
                || (line.Bold && IsCentered(line.Left, line.Right, line.Size) != IsCentered(current[^1].Left, current[^1].Right, current[^1].Size))
                || (bullet != null && !ContinuesItem(current, line, right))
                || (bullet == null && EndsParagraph(current[^1], line, left, right));

            if (breaks)
            {
                if (current != null) yield return Make(current, bullet, indent);
                current = new List<Line>();
                bullet = lineBullet;
                indent = lineBullet != null && line.Left > left + line.Size ? 1 : 0;
            }
            current!.Add(line);
        }
        if (current != null) yield return Make(current, bullet, indent);
    }

    /// <summary>
    /// A list item goes on with lines indented under its text (hanging indent), or with lines back at
    /// the margin when the item's first line starts indented and the line above ran to the right edge.
    /// </summary>
    private static bool ContinuesItem(List<Line> item, Line line, double right)
    {
        if (line.Left > item[0].Left + line.Size * 0.3) return true;
        bool full = item[^1].Right >= right - Math.Max(line.Size * 2, (right - line.Left) * 0.15);
        return full && line.Left < item[0].Left - line.Size && !".!?:;".Contains(item[^1].Text[^1]);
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
    [GeneratedRegex(@"^\s*([•◦▪▫●○■□‣⁃·]\s*|([*\-–]|\(?\d{1,3}[.)]|\(?\p{Ll}[)]|\([ivx]{2,4}\))\s+|(\d{1,3}|\p{Ll})[.)](?=\p{Lu}))")]
    private static partial Regex Marker();
}

/// <summary>Learns the body font size of a document and maps larger sizes to heading levels.</summary>
internal sealed class Typography
{
    private readonly double _body;
    private readonly List<double> _headingSizes;
    private readonly bool _centeredTitles;

    private Typography(double body, List<double> headingSizes, bool centeredTitles)
    {
        _body = body;
        _headingSizes = headingSizes;
        _centeredTitles = centeredTitles;
    }

    /// <summary>Level for bold labels at the margin, and run-in labels such as "Madde 12 –".</summary>
    public int LabelLevel => Math.Min(_headingSizes.Count + (_centeredTitles ? 2 : 1), 6);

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

        // Documents that centre their part titles use left-aligned bold lines one level lower
        bool centered = list.Count(g => IsBodyTitle(g, body) && g.Centered) >= 2;
        return new Typography(body, headingSizes, centered);
    }

    public int? HeadingLevel(TextGroup group)
    {
        if (!LooksLikeHeading(group)) return null;

        var size = Math.Round(group.Size * 2) / 2;
        int index = _headingSizes.FindIndex(s => Math.Abs(s - size) < 0.6);
        if (index >= 0) return index + 1;
        if (!IsBodyTitle(group, _body)) return null;
        return group.Centered || !_centeredTitles ? Math.Min(_headingSizes.Count + 1, 6) : LabelLevel;
    }

    private static bool IsBodyTitle(TextGroup group, double body) =>
        group.Size < body * 1.15 && group.Bold && !group.Text.EndsWith('.') && !group.Text.StartsWith('(') &&
        (group.Lines.Count == 1 ? group.Text.Length <= 80 : group.Centered && group.Text.Length <= 120);

    private static bool LooksLikeHeading(TextGroup group) =>
        group.Bullet == null && group.Lines.Count <= 3 && group.Text.Length is > 1 and <= 200 && group.Text.Any(char.IsLetter);
}

/// <summary>Finds tables drawn as aligned columns of text, with or without ruling lines.</summary>
internal static partial class TableDetector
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
            if (run.Count > 0)
            {
                var last = run[^1].Line;
                if (last.Bottom - line.Top > Math.Max(last.Size, line.Size) * 2.2) Close();
            }
            if (cells.Count < 2 && !InsideColumn(line, cells, run)) { Close(); continue; }
            run.Add((line, cells));
        }
        Close();
        return tables;
    }

    /// <summary>
    /// A line with one segment stays in the table when it fits inside a column of the lines above:
    /// a long description cell that wraps on alone while the other columns are already done.
    /// </summary>
    private static bool InsideColumn(Line line, List<Segment> cells, List<(Line Line, List<Segment> Cells)> run)
    {
        // A bold line or a wider gap starts a heading or a paragraph below the table
        if (cells.Count != 1 || run.Count == 0 || run[0].Cells.Count < 2 || line.Bold) return false;
        if (run[^1].Line.Bottom - line.Top > line.Size * 1.8) return false;
        var cell = cells[0];
        var columns = Columns(run.Where(r => r.Cells.Count > 1).SelectMany(r => r.Cells));
        if (columns.Count < 2) return false;

        // Wrapped lines may run longer than the first line of the cell, up to the start of the next column
        double size = run[^1].Line.Size;
        for (int i = 0; i < columns.Count; i++)
        {
            double limit = i + 1 < columns.Count ? columns[i + 1].Left - size * 0.5 : columns[i].Right + size;
            if (cell.Left >= columns[i].Left - size && cell.Right <= limit && (i == 0 || cell.Left > columns[i - 1].Right)) return true;
        }
        return false;
    }

    private static Found? Build(List<(Line Line, List<Segment> Cells)> run)
    {
        // Lines that wrap a single cell carry no column evidence of their own
        // A table that wraps onto a new page may open with a single full row followed by its wrapped cells
        var multi = run.Where(r => r.Cells.Count > 1).ToList();
        if (multi.Count < 3 && !(multi.Count >= 1 && multi.Max(r => r.Cells.Count) >= 3 && run.Count >= 4)) return null;

        // Two columns of prose also split into wide segments; tables hold short cells
        var lengths = multi.SelectMany(r => r.Cells).Select(c => c.Text.Length).OrderBy(n => n).ToList();
        if (lengths[lengths.Count / 2] > 40) return null;

        // Bulleted text laid out in columns is a list, not a table
        var texts = multi.SelectMany(r => r.Cells).Select(c => c.Text).ToList();
        if (texts.Count(t => TextGroup.IsBulletGlyph(t[..1])) > texts.Count / 2) return null;

        var columns = Columns(run.SelectMany(r => r.Cells));
        if (columns.Count < 2) return null;

        // Justified prose has wide gaps in some lines only, which yields far more columns than a typical row fills
        var perRow = multi.Select(r => r.Cells.Count).OrderBy(n => n).ToList();
        if (columns.Count > 2 * perRow[perRow.Count / 2]) return null;

        // Wrapped cell text sits closer to the line above than separate rows do
        var gaps = run.Zip(run.Skip(1), (a, b) => a.Line.Bottom - b.Line.Top).ToList();
        double wrapLimit = gaps.Min() < gaps.Max() * 0.6 ? (gaps.Min() + gaps.Max()) / 2 : double.NegativeInfinity;

        var placed = run.Select(r =>
        {
            var row = new string[columns.Count];
            foreach (var cell in r.Cells)
            {
                int c = columns.FindIndex(col => cell.Center >= col.Left && cell.Center <= col.Right);
                if (c < 0) c = columns.Select((col, k) => (d: Math.Abs(cell.Center - (col.Left + col.Right) / 2), k)).MinBy(x => x.d).k;
                row[c] = row[c] == null ? cell.Text : row[c] + " " + cell.Text;
            }
            return row;
        }).ToList();

        // A column filled once per record (a code, a date, an amount) marks where each record starts; every other line
        // wraps the cells of the record above, and the lines before the first record make up the header
        int key = -1;
        if (run.Count >= 4 && run.Count(r => r.Cells.Count == 1) >= 2)
        {
            var counts = Enumerable.Range(0, columns.Count).Select(c => placed.Count(r => r[c] != null)).ToList();
            int k = counts.IndexOf(counts.Min());
            if ((counts[k] >= 2 || placed[0][k] != null) && counts[k] * 2 <= run.Count
                && placed.All(r => r[k] != null || r.Count(v => v != null) < columns.Count)) key = k;
        }

        var rows = new List<string[]>();
        for (int i = 0; i < run.Count; i++)
        {
            var row = placed[i];
            bool wrapped = i > 0 && gaps[i - 1] < wrapLimit;
            // Records numbered in the first column start where the next number does
            bool numbered = rows.Count > 0 && Number(row[0]) is { } n && Number(rows[^1][0]) == n - 1;
            bool continues = !numbered && (key >= 0
                ? row[key] == null
                : wrapped || (rows.Count > 1 && row[0] == null && row.Count(v => v != null) < columns.Count));

            // A row with an empty first column continues the cells of the row above
            if (rows.Count > 0 && continues)
            {
                for (int c = 0; c < row.Length; c++)
                    if (row[c] != null) rows[^1][c] = rows[^1][c] == null ? row[c] : PdfReader.JoinText(rows[^1][c], row[c]);
                continue;
            }
            rows.Add(row);
        }

        // Header lines staggered over several baselines end up split before the first record
        if (key >= 0 && rows.Count > 2 && rows[0][key] == null && Number(rows[0][0]) == null)
        {
            for (int c = 0; c < rows[0].Length; c++)
                if (rows[0][c] != null) rows[1][c] = rows[1][c] == null ? rows[0][c] : rows[0][c] + " " + rows[1][c];
            rows.RemoveAt(0);
        }

        var result = rows.Select(r => (IReadOnlyList<string>)r.Select(v => v ?? "").ToList()).ToList();
        return new Found(result, run.SelectMany(r => r.Line.Words).ToList(), run[0].Line.Top);
    }

    /// <summary>"6." or "12)" opening a cell numbers a new record, unlike "2.5 kg" or a wrapped line.</summary>
    [GeneratedRegex(@"^\(?(\d{1,3})[.)](?=\s|\p{L}|$)")]
    private static partial Regex RecordNumber();

    private static int? Number(string? cell) =>
        cell != null && RecordNumber().Match(cell) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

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
