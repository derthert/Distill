using System.Text.RegularExpressions;
using UglyToad.PdfPig.Content;

namespace Distill.Readers;

/// <summary>
/// Finds footnotes on a page: small raised numbers in the text become [^n] references,
/// and the block of smaller text at the foot of the page becomes footnote definitions.
/// </summary>
internal static partial class Footnotes
{
    public sealed record Note(string Label, string Text);

    public sealed record Result(List<Word> Words, List<Note> Notes, string? Continued);

    public static Result Extract(List<Word> words, int page, HashSet<string> usedLabels)
    {
        double body = BodySize(words);
        words = JoinOrdinals(words.SelectMany(SplitRaised).ToList(), body);
        var marks = words.Where(w => NoteNumber().IsMatch(w.Text) && Size(w) <= body * 0.8).ToList();
        if (marks.Count == 0) return new Result(words, new(), null);

        var others = words.Except(marks).ToList();
        var lines = Line.Group(others);

        var leading = new Dictionary<Line, string>();
        var leadingMarks = new Dictionary<Line, Word>();
        var references = new List<(Word Host, Word Mark)>();
        var orphans = new List<Word>();
        foreach (var mark in marks)
        {
            var host = Host(mark, lines);
            if (host == null)
            {
                // A mark left between lines at the margin wrapped off the end of the line above
                var above = lines.Where(l => l.Bottom > mark.BoundingBox.Bottom && l.Bottom - mark.BoundingBox.Bottom < l.Size * 1.5)
                    .MinBy(l => l.Bottom - mark.BoundingBox.Bottom);
                if (above != null && !char.IsDigit(mark.Text[0])) references.Add((above.Words.MaxBy(w => w.BoundingBox.Right)!, mark));
                else orphans.Add(mark);
                continue;
            }

            var before = host.Words.Where(w => w.BoundingBox.Right <= mark.BoundingBox.Left + 1).MaxBy(w => w.BoundingBox.Right);
            if (before == null)
            {
                var digits = mark.Text.Trim('(', ')');
                if (digits.Length <= 4 && (mark.Text.Length <= 3 || mark.Text[0] == '(') && leading.TryAdd(host, digits)) leadingMarks[host] = mark;
                else orphans.Add(mark);
            }
            else references.Add((before, mark));
        }

        // The foot zone: lines in a smaller size below the last line of body text
        var bodyLines = lines.Where(l => l.Size >= body * 0.95).ToList();
        double floor = bodyLines.Count > 0 ? bodyLines.Min(l => l.Bottom) : double.MaxValue;
        var zone = lines.Where(l => l.Top <= floor && l.Size < body * 0.95).OrderByDescending(l => l.Top).ToList();
        if (!zone.Any(leading.ContainsKey)) zone = SameSizeZone(lines, leading);

        var notes = new List<Note>();
        var labels = new Dictionary<string, string>();
        string? continued = null;
        string? number = null;
        string text = "";

        void Close()
        {
            if (number == null) { if (text.Length > 0) continued = text; }
            else
            {
                var label = usedLabels.Add(number) ? number : $"{number}-p{page}";
                usedLabels.Add(label);
                labels[number] = label;
                notes.Add(new Note(label, Inline.Normalize(text)));
            }
            text = "";
        }

        foreach (var line in zone)
        {
            if (leading.TryGetValue(line, out var n)) { Close(); number = n; }
            text = text.Length == 0 ? line.Text : PdfReader.JoinText(text, line.Text);
        }
        if (zone.Count > 0) Close();

        // Leading marks outside the foot zone are ordinary text, except "(12)" opening a line: an endnote, kept with its
        // text and resolved once the whole document is read
        var zoneSet = zone.ToHashSet();
        var merged = references.GroupBy(r => r.Host).ToDictionary(g => g.Key, g => WithReferences(g.Key, g.Select(r => r.Mark), labels));
        double margin = lines.Min(l => l.Left);
        foreach (var (line, mark) in leadingMarks)
        {
            if (zoneSet.Contains(line)) continue;
            var first = line.Words.MinBy(w => w.BoundingBox.Left)!;
            var host = merged.GetValueOrDefault(first, first);
            var like = host.Letters[0];

            // Indented, it opens an endnote; at the margin it is a reference that wrapped to the start of the line
            bool opens = mark.BoundingBox.Left > margin + line.Size;
            var placeholder = (opens ? EndnoteStart : EndnoteRef) + mark.Text + EndnoteEnd;
            var lead = opens ? new[] { Copy(like, placeholder), Copy(like, " ") } : new[] { Copy(like, placeholder) };
            merged[first] = new Word(lead.Concat(host.Letters).ToList());
        }

        var zoneWords = zone.SelectMany(l => l.Words).ToHashSet();
        var result = others.Where(w => !zoneWords.Contains(w)).Select(w => merged.GetValueOrDefault(w, w)).Concat(orphans).ToList();
        return new Result(result, notes, continued);
    }

    /// <summary>
    /// Some documents set their footnotes in the body size. Then the zone starts at a numbered line in the lower part of
    /// the page that sits clearly apart from the text above it.
    /// </summary>
    private static List<Line> SameSizeZone(List<Line> lines, Dictionary<Line, string> leading)
    {
        if (lines.Count < 3) return new();
        var ordered = lines.OrderByDescending(l => l.Top).ToList();
        double top = ordered[0].Top, bottom = ordered[^1].Bottom;
        var gaps = ordered.Zip(ordered.Skip(1), (a, b) => a.Bottom - b.Top).Where(g => g > 0).OrderBy(g => g).ToList();
        double usual = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;

        for (int i = 1; i < ordered.Count; i++)
        {
            var line = ordered[i];
            if (!leading.ContainsKey(line) || line.Top > bottom + (top - bottom) * 0.4) continue;
            double gap = ordered[i - 1].Bottom - line.Top;
            if (gap > Math.Max(usual * 1.8, line.Size * 0.8)) return ordered.Skip(i).ToList();
        }
        return new();
    }

    /// <summary>The line a raised mark belongs to: it sits in that line's upper half and its text is larger.</summary>
    private static Line? Host(Word mark, List<Line> lines)
    {
        var box = mark.BoundingBox;
        return lines
            .Where(l => l.Size > Size(mark) * 1.15
                && box.Bottom > l.Bottom + (l.Top - l.Bottom) * 0.15
                && box.Bottom < l.Top + 1
                && box.Left >= l.Left - l.Size * 2
                && box.Left <= l.Right + l.Size)
            .MinBy(l => Math.Abs(box.Bottom - l.Middle));
    }

    /// <summary>"KANUNU" with raised "12" becomes "KANUNU[^1][^2]" when notes 1 and 2 exist; a raised number with no note ("m2") stays plain.</summary>
    private static Word WithReferences(Word host, IEnumerable<Word> marks, Dictionary<string, string> labels)
    {
        var letters = host.Letters.ToList();
        foreach (var mark in marks.OrderBy(m => m.BoundingBox.Left))
        {
            string value;
            var digits = mark.Text.Trim('(', ')');
            if (mark.Text[0] == '(')
                value = string.Concat(Regex.Matches(mark.Text, @"\((\d+)\)").Select(m =>
                    labels.TryGetValue(m.Groups[1].Value, out var own) ? $"[^{own}]" : EndnoteRef + m.Value + EndnoteEnd));
            else if (labels.TryGetValue(mark.Text, out var label)) value = $"[^{label}]";
            else if (Split(mark.Text, labels) is { } parts) value = string.Concat(parts.Select(n => $"[^{labels[n]}]"));
            // "(Mülga: ...)14": a number right after a closing bracket is a note reference, maybe to an endnote
            else if (mark.Text.All(char.IsDigit) && mark.Text.Length <= 3 && host.Text.EndsWith(')')) value = EndnoteRef + mark.Text + EndnoteEnd;
            else value = mark.Text;

            var first = mark.Letters[0];
            letters.Add(new Letter(value, first.BoundingBox, first.GlyphRectangleLoose,
                first.StartBaseLine, mark.Letters[^1].EndBaseLine, mark.BoundingBox.Width, first.FontSize, first.FontDetails,
                first.RenderingMode, first.StrokeColor, first.FillColor, first.PointSize, first.TextSequence));
        }
        return new Word(letters);
    }

    /// <summary>Placeholders for endnotes, which only resolve once every page is read: start of a note, a reference, end.</summary>
    public const char EndnoteStart = '\uE000', EndnoteRef = '\uE001', EndnoteEnd = '\uE002';

    private static Letter Copy(Letter like, string value) =>
        new(value, like.BoundingBox, like.GlyphRectangleLoose, like.StartBaseLine, like.StartBaseLine, 0, like.FontSize,
            like.FontDetails, like.RenderingMode, like.StrokeColor, like.FillColor, like.PointSize, like.TextSequence);

    /// <summary>A raised ordinal suffix ("77" + "th") belongs to the number before it, not on a line of its own.</summary>
    private static List<Word> JoinOrdinals(List<Word> words, double body)
    {
        var suffixes = words.Where(w => Ordinal().IsMatch(w.Text) && Size(w) <= body * 0.8).ToList();
        if (suffixes.Count == 0) return words;

        var others = words.Except(suffixes).ToList();
        var lines = Line.Group(others);
        var joined = new Dictionary<Word, Word>();
        var used = new HashSet<Word>();
        foreach (var suffix in suffixes)
        {
            var box = suffix.BoundingBox;
            var number = Host(suffix, lines)?.Words
                .Where(w => w.BoundingBox.Right <= box.Left + 1 && box.Left - w.BoundingBox.Right < Size(suffix) && char.IsDigit(w.Text[^1]))
                .MaxBy(w => w.BoundingBox.Right);
            if (number == null) continue;
            var host = joined.GetValueOrDefault(number, number);
            joined[number] = new Word(host.Letters.Concat(suffix.Letters).ToList());
            used.Add(suffix);
        }
        return words.Where(w => !used.Contains(w)).Select(w => joined.GetValueOrDefault(w, w)).ToList();
    }

    [GeneratedRegex(@"^(st|nd|rd|th)$")]
    private static partial Regex Ordinal();

    /// <summary>
    /// Adjacent marks print as one number: "4243" is notes 42 and 43, "12" notes 1 and 2. The split must use notes that
    /// exist and that rise one by one; otherwise null.
    /// </summary>
    private static List<string>? Split(string digits, Dictionary<string, string> labels)
    {
        if (!digits.All(char.IsDigit)) return null;
        List<string>? Walk(int at, int? previous)
        {
            if (at == digits.Length) return new List<string>();
            for (int len = 1; len <= 3 && at + len <= digits.Length; len++)
            {
                var part = digits.Substring(at, len);
                if (part[0] == '0' || !labels.ContainsKey(part)) continue;
                int n = int.Parse(part);
                if (previous != null && n != previous + 1) continue;
                if (Walk(at + len, n) is { } rest) { rest.Insert(0, part); return rest; }
            }
            return null;
        }
        return Walk(0, null);
    }

    /// <summary>A raised number printed tight against its word ("153" + "86") is read as one word; split it off.</summary>
    private static IEnumerable<Word> SplitRaised(Word word)
    {
        var letters = word.Letters;
        if (letters.Count < 2) return new[] { word };
        double size = letters.Max(l => l.PointSize);
        int start = letters.Count;
        while (start > 1 && char.IsDigit(letters[start - 1].Value[0]) && letters[start - 1].PointSize <= size * 0.8) start--;
        if (start == letters.Count || letters[start].StartBaseLine.Y <= letters[0].StartBaseLine.Y + size * 0.15) return new[] { word };
        return new[] { new Word(letters.Take(start).ToList()), new Word(letters.Skip(start).ToList()) };
    }

    private static double BodySize(List<Word> words) =>
        words.SelectMany(w => w.Letters)
            .Where(l => l.PointSize > 1.01 && !string.IsNullOrWhiteSpace(l.Value))
            .GroupBy(l => Math.Round(l.PointSize * 2) / 2)
            .MaxBy(g => g.Count())?.Key ?? 10;

    private static double Size(Word word) => word.Letters.Max(l => l.PointSize);

    [GeneratedRegex(@"^(\d{1,9}|\*{1,3}|(\(\d{1,4}\)){1,12})$")]
    private static partial Regex NoteNumber();
}
