using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace Distill.Readers;

internal static partial class PdfReader
{
    private const double MarginBand = 0.1;

    public static DistilledDocument Read(Stream stream, DistillOptions options)
    {
        using var pdf = PdfDocument.Open(stream);
        var pages = pdf.GetPages().Select(ReadPage).ToList();

        if (options.RemoveHeadersAndFooters) RemoveRunningText(pages);

        var items = pages.SelectMany(p => Layout(p)).ToList();
        var style = Typography.From(items.OfType<TextGroup>());
        return new DistilledDocument(SourceFormat.Pdf, Emit(items, style), pdf.NumberOfPages);
    }

    private static PageText ReadPage(Page page)
    {
        var words = page.GetWords(NearestNeighbourWordExtractor.Instance)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .ToList();
        return new PageText(page.Number, page.Height, Line.Group(words).Select(AttachBullet).ToList());
    }

    /// <summary>A bullet or step number set apart from its text would otherwise read as a table column.</summary>
    private static Line AttachBullet(Line line)
    {
        if (line.Words.Count < 2 || !ListMarker().IsMatch(line.Words[0].Text)) return line;
        if (line.Words[1].BoundingBox.Left - line.Words[0].BoundingBox.Right < line.Size * 0.8) return line;
        var merged = new Word(line.Words[0].Letters.Concat(line.Words[1].Letters).ToList());
        return Line.From(line.Words.Skip(2).Prepend(merged));
    }

    [GeneratedRegex(@"^([•◦▪▫●○■□‣⁃·]|\d{1,3}[.)]|[a-z][.)])$")]
    private static partial Regex ListMarker();

    /// <summary>Drops lines in the top and bottom margins that repeat across pages, and bare page numbers.</summary>
    private static void RemoveRunningText(List<PageText> pages)
    {
        static bool InMargin(PageText page, Line line) =>
            line.Top > page.Height * (1 - MarginBand) || line.Bottom < page.Height * MarginBand;

        var counts = pages
            .SelectMany(p => p.Lines.Where(l => InMargin(p, l)).Select(l => Fingerprint(l.Text)).Distinct())
            .GroupBy(k => k)
            .ToDictionary(g => g.Key, g => g.Count());
        // Chapter names in footers repeat only within their chapter, so a few pages is enough
        int threshold = Math.Min(3, Math.Max(2, (pages.Count + 1) / 2));

        foreach (var page in pages)
            page.Lines.RemoveAll(l => InMargin(page, l) && (counts[Fingerprint(l.Text)] >= threshold || PageNumber().IsMatch(l.Text)));
    }

    private static string Fingerprint(string text) => Digits().Replace(text.ToLowerInvariant(), "#").Trim();

    /// <summary>Finds tables on a page, then orders the remaining text into blocks.</summary>
    private static IEnumerable<object> Layout(PageText page)
    {
        var tables = TableDetector.Find(page.Lines);
        var used = tables.SelectMany(t => t.Lines).ToHashSet();
        var words = page.Lines.Where(l => !used.Contains(l)).SelectMany(l => l.Words).ToList();

        var groups = new List<TextGroup>();
        if (words.Count > 0)
        {
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
            foreach (var block in UnsupervisedReadingOrderDetector.Instance.Get(blocks))
                groups.AddRange(TextGroup.Split(block.TextLines.Select(l => Line.From(l.Words)).ToList(), page.Number));
        }

        // Each table goes before the first text block that sits below its top edge
        var result = new List<object>(groups);
        foreach (var table in tables.OrderByDescending(t => t.Top))
        {
            int index = result.FindIndex(o => o is TextGroup g && g.Top < table.Top);
            result.Insert(index < 0 ? result.Count : index, new PageTable(table.Rows, page.Number, table.Top));
        }
        return result;
    }

    private static List<Block> Emit(List<object> items, Typography style)
    {
        var blocks = new List<Block>();
        foreach (var item in items)
        {
            if (item is PageTable table)
            {
                blocks.Add(new Table(table.Rows) { Page = table.Page });
                continue;
            }

            var group = (TextGroup)item;
            var text = DotLeader().Replace(group.Text, "");
            if (text.Length == 0) continue;

            if (group.Bullet is { } bullet)
                blocks.Add(new ListItem(text, group.Indent > 0 ? 1 : 0, bullet.Ordered) { Page = group.Page });
            else if (style.HeadingLevel(group) is { } level)
                blocks.Add(new Heading(level, text) { Page = group.Page });
            else if (blocks.LastOrDefault() is Paragraph previous && ContinuesOnNextPage(previous, group, text))
                blocks[^1] = previous with { Text = JoinText(previous.Text, text) };
            else
                blocks.Add(new Paragraph(text) { Page = group.Page });
        }
        return blocks;
    }

    private static bool ContinuesOnNextPage(Paragraph previous, TextGroup next, string text) =>
        previous.Page < next.Page && !SentenceEnd().IsMatch(previous.Text) && char.IsLower(text[0]);

    internal static string JoinText(string left, string right)
    {
        // "infor-" + "mation" becomes "information"
        if (left.EndsWith('-') && left.Length > 1 && char.IsLetter(left[^2]) && right.Length > 0 && char.IsLower(right[0]))
            return left[..^1] + right;
        return left + " " + right;
    }

    [GeneratedRegex(@"^\s*(page\s*)?[-–(]?\s*\d{1,4}\s*[-–)]?\s*((of|/)\s*\d{1,4})?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>Table-of-contents leaders: "Overview ........ 12".</summary>
    [GeneratedRegex(@"\s*(\.\s?){4,}\s*\d*\s*$")]
    private static partial Regex DotLeader();

    [GeneratedRegex(@"[.!?:;""')\]]\s*$")]
    private static partial Regex SentenceEnd();

    private sealed record PageText(int Number, double Height, List<Line> Lines);

    private sealed record PageTable(IReadOnlyList<IReadOnlyList<string>> Rows, int Page, double Top);
}
