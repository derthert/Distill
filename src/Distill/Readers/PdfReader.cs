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
        var images = new ImageStore(options.ExtractImages);
        var pages = pdf.GetPages().Select(p => ReadPage(p, options, images)).ToList();

        if (options.RemoveHeadersAndFooters) RemoveRunningText(pages);

        var items = pages.SelectMany(Layout).ToList();
        var style = Typography.From(items.OfType<TextGroup>());
        return new DistilledDocument(SourceFormat.Pdf, Emit(items, style), pdf.NumberOfPages, images.Images);
    }

    private static PageText ReadPage(Page page, DistillOptions options, ImageStore images)
    {
        var words = page.GetWords(NearestNeighbourWordExtractor.Instance)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .ToList();
        var lines = Line.Group(words).Select(AttachBullet).ToList();
        var ruled = RuledTables.Find(page.Paths, lines);

        // A page with pictures but no text is a scan: hand it to OCR when an engine is set
        bool scanned = words.Count == 0 && options.Ocr != null;
        var pictures = new List<Placed>();
        var recognized = new List<Block>();
        if (images.Enabled || scanned)
        {
            foreach (var image in Pictures(page).OrderByDescending(i => i.BoundingBox.Top))
            {
                if (Encode(image) is not var (data, type)) continue;
                if (scanned) recognized.AddRange(Ocr.Paragraphs(options.Ocr!.Recognize(data, type), page.Number));
                if (image.WidthInSamples >= 24 && image.HeightInSamples >= 24 && images.Add(data, type, page.Number) is { } name)
                    pictures.Add(new Placed(new Image("", name) { Page = page.Number }, image.BoundingBox.Top));
            }
        }
        return new PageText(page.Number, page.Height, lines, ruled, pictures, recognized);
    }

    private static IEnumerable<IPdfImage> Pictures(Page page)
    {
        try { return page.GetImages().Where(i => !i.IsImageMask).ToList(); }
        catch (Exception) { return Array.Empty<IPdfImage>(); }
    }

    private static (byte[] Data, string Type)? Encode(IPdfImage image)
    {
        try
        {
            var raw = image.RawBytes.ToArray();
            if (ImageStore.MediaTypeOf(raw) == "image/jpeg") return (raw, "image/jpeg");
            if (image.TryGetPng(out var png)) return (png, "image/png");
        }
        catch (Exception)
        {
            // Unsupported colour spaces and filters are skipped rather than failing the document
        }
        return null;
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
        if (page.Recognized.Count > 0) return page.Pictures.Select(p => (object)p.Block).Concat(page.Recognized);

        // Ruled tables are certain; aligned-column tables are looked for in the remaining lines
        var used = page.Ruled.SelectMany(t => t.Words).ToHashSet();
        var tables = page.Ruled.Concat(TableDetector.Find(page.Lines.Where(l => !l.Words.Any(used.Contains)).ToList())).ToList();
        used.UnionWith(tables.SelectMany(t => t.Words));
        var words = page.Lines.SelectMany(l => l.Words).Where(w => !used.Contains(w)).ToList();

        var result = new List<object>();
        if (words.Count > 0)
        {
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
            foreach (var block in UnsupervisedReadingOrderDetector.Instance.Get(blocks))
                result.AddRange(TextGroup.Split(block.TextLines.Select(l => Line.From(l.Words)).ToList(), page.Number));
        }

        // Tables and pictures go before the first item that sits below their top edge
        var placed = tables.Select(t => new Placed(new Table(t.Rows) { Page = page.Number }, t.Top)).Concat(page.Pictures);
        foreach (var item in placed.OrderByDescending(p => p.Top))
        {
            int index = result.FindIndex(o => Top(o) < item.Top);
            result.Insert(index < 0 ? result.Count : index, item);
        }
        return result;
    }

    private static double Top(object item) => item switch
    {
        TextGroup g => g.Top,
        Placed p => p.Top,
        _ => double.MaxValue,
    };

    private static List<Block> Emit(List<object> items, Typography style)
    {
        var blocks = new List<Block>();
        foreach (var item in items)
        {
            if ((item is Placed placed ? placed.Block : item) is Block block)
            {
                blocks.Add(block);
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

    private sealed record PageText(int Number, double Height, List<Line> Lines, List<TableDetector.Found> Ruled, List<Placed> Pictures, List<Block> Recognized);

    /// <summary>A table or picture with the height it starts at, for placing it among the text.</summary>
    private sealed record Placed(Block Block, double Top);
}
