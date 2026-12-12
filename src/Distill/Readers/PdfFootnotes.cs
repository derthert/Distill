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
        var references = new List<(Word Host, Word Mark)>();
        var orphans = new List<Word>();
        foreach (var mark in marks)
        {
            var host = Host(mark, lines);
            if (host == null) { orphans.Add(mark); continue; }

            var before = host.Words.Where(w => w.BoundingBox.Right <= mark.BoundingBox.Left + 1).MaxBy(w => w.BoundingBox.Right);
            if (before == null) leading.TryAdd(host, mark.Text);
            else references.Add((before, mark));
        }

        // The foot zone: lines in a smaller size below the last line of body text
        var bodyLines = lines.Where(l => l.Size >= body * 0.95).ToList();
        double floor = bodyLines.Count > 0 ? bodyLines.Min(l => l.Bottom) : double.MaxValue;
        var zone = lines.Where(l => l.Top <= floor && l.Size < body * 0.95).OrderByDescending(l => l.Top).ToList();
        if (!zone.Any(leading.ContainsKey)) zone.Clear();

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

        // Leading marks outside the foot zone are ordinary text
        var zoneSet = zone.ToHashSet();
        orphans.AddRange(marks.Where(m => Host(m, lines) is { } h && !zoneSet.Contains(h) && leading.ContainsKey(h) && !references.Any(r => r.Mark == m)));

        var zoneWords = zone.SelectMany(l => l.Words).ToHashSet();
        var merged = references.GroupBy(r => r.Host).ToDictionary(g => g.Key, g => WithReferences(g.Key, g.Select(r => r.Mark), labels));
        var result = others.Where(w => !zoneWords.Contains(w)).Select(w => merged.GetValueOrDefault(w, w)).Concat(orphans).ToList();
        return new Result(result, notes, continued);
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
            if (labels.TryGetValue(mark.Text, out var label)) value = $"[^{label}]";
            else if (mark.Text.All(char.IsDigit) && mark.Text.All(d => labels.ContainsKey(d.ToString())))
                value = string.Concat(mark.Text.Select(d => $"[^{labels[d.ToString()]}]"));
            else value = mark.Text;

            var first = mark.Letters[0];
            letters.Add(new Letter(value, first.BoundingBox, first.GlyphRectangleLoose,
                first.StartBaseLine, mark.Letters[^1].EndBaseLine, mark.BoundingBox.Width, first.FontSize, first.FontDetails,
                first.RenderingMode, first.StrokeColor, first.FillColor, first.PointSize, first.TextSequence));
        }
        return new Word(letters);
    }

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

    [GeneratedRegex(@"^(\d{1,3}|\*{1,3})$")]
    private static partial Regex NoteNumber();
}
