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
        var labels = new HashSet<string>();
        var pages = pdf.GetPages().Select(p => ReadPage(p, options, images, labels)).ToList();
        JoinContinuedNotes(pages);

        if (options.RemoveHeadersAndFooters) RemoveRunningText(pages);

        var items = pages.SelectMany(Layout).ToList();
        var style = Typography.From(items.OfType<TextGroup>());
        return new DistilledDocument(SourceFormat.Pdf, Divisions(ResolveEndnotes(Emit(items, style), labels)), pdf.NumberOfPages, images.Images);
    }

    private static PageText ReadPage(Page page, DistillOptions options, ImageStore images, HashSet<string> labels)
    {
        var words = page.GetWords(NearestNeighbourWordExtractor.Instance)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .ToList();
        var notes = Footnotes.Extract(words, page.Number, labels);
        words = notes.Words;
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
        return new PageText(page.Number, page.Height, lines, ruled, pictures, recognized, notes.Notes, notes.Continued);
    }

    /// <summary>A footnote too long for its page carries on, without a number, at the foot of the next one.</summary>
    private static void JoinContinuedNotes(List<PageText> pages)
    {
        for (int i = 1; i < pages.Count; i++)
        {
            if (pages[i].ContinuedNote is not { } rest) continue;
            var owner = pages.Take(i).LastOrDefault(p => p.Notes.Count > 0);
            if (owner == null) continue;
            var last = owner.Notes[^1];
            owner.Notes[^1] = last with { Text = Inline.Normalize(JoinText(last.Text, rest)) };
        }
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
        // Keep a space between the marker and its text, or "1." and "Product" read as "1.Product"
        var last = line.Words[0].Letters[^1];
        var space = new Letter(" ", last.BoundingBox, last.GlyphRectangleLoose, last.EndBaseLine, line.Words[1].Letters[0].StartBaseLine,
            last.Width, last.FontSize, last.FontDetails, last.RenderingMode, last.StrokeColor, last.FillColor, last.PointSize, last.TextSequence);
        var merged = new Word(line.Words[0].Letters.Append(space).Concat(line.Words[1].Letters).ToList());
        return Line.From(line.Words.Skip(2).Prepend(merged));
    }

    [GeneratedRegex(@"^([•◦▪▫●○■□‣⁃·]|\(?\d{1,3}[.)]|\(?\p{Ll}[.)]|\([ivx]{2,4}\))$")]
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

        // A running title is still the document's title: keep its first copy at the top of the first page
        Line? title = pages.Count > 0 ? pages[0].Lines.Where(l => l.Top > pages[0].Height * (1 - MarginBand) && !PageNumber().IsMatch(l.Text)
            && l.Text.Count(char.IsLetter) >= 8 && counts[Fingerprint(l.Text)] >= threshold).MaxBy(l => l.Top) : null;
        if (title != null && pages[0].Lines.Any(l => l != title && !PageNumber().IsMatch(l.Text)
            && (l.Size > title.Size * 1.05 || (l.Top > title.Top && counts[Fingerprint(l.Text)] < threshold)))) title = null;

        foreach (var page in pages)
            page.Lines.RemoveAll(l => l != title && InMargin(page, l) && (counts[Fingerprint(l.Text)] >= threshold || PageNumber().IsMatch(l.Text)));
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
            double left = words.Min(w => w.BoundingBox.Left), right = words.Max(w => w.BoundingBox.Right);
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
            foreach (var block in UnsupervisedReadingOrderDetector.Instance.Get(blocks))
                result.AddRange(TextGroup.Split(block.TextLines.Select(l => Line.From(l.Words)).ToList(), page.Number, left, right));
        }

        // Tables and pictures go before the first item that sits below their top edge
        var placed = tables.Select(t => new Placed(new Table(t.Rows) { Page = page.Number, RowPages = t.Rows.Select(_ => page.Number).ToList() }, t.Top)).Concat(page.Pictures);
        foreach (var item in placed.OrderByDescending(p => p.Top))
        {
            int index = result.FindIndex(o => Top(o) < item.Top);
            result.Insert(index < 0 ? result.Count : index, item);
        }

        // Footnotes close their page, so a chunk keeps them near the text that cites them
        result.AddRange(page.Notes.Select(n => (object)new Footnote(n.Label, n.Text) { Page = page.Number }));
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
                int before = blocks.FindLastIndex(b => b is not Footnote);
                if (block is Table table && before >= 0 && blocks[before] is Table above && Continues(above, table))
                {
                    int skip = SameRow(table.Rows[0], above.Rows[0]) ? 1 : 0;

                    // A cell cut by the page break: the new page opens with a row holding only the rest of that cell
                    if (table.Page > above.Page && table.Rows.Count > skip && above.Rows.Count > 1
                        && table.Rows[skip].Count(v => v.Length > 0) == 1 && table.Rows[skip].ToList().FindIndex(v => v.Length > 0) is var cut
                        && cut < above.Rows[^1].Count && above.Rows[^1][cut].Length > 0 && above.Rows[^1].Count(v => v.Length > 0) > 1)
                    {
                        var tail = above.Rows[^1].ToList();
                        tail[cut] = JoinText(tail[cut], table.Rows[skip][cut]);
                        above = above with { Rows = above.Rows.Take(above.Rows.Count - 1).Append(tail).ToList() };
                        table = table with { Rows = table.Rows.Take(skip).Concat(table.Rows.Skip(skip + 1)).ToList(),
                            RowPages = table.RowPages?.Take(skip).Concat(table.RowPages.Skip(skip + 1)).ToList() };
                    }
                    blocks[before] = above with
                    {
                        Rows = above.Rows.Concat(table.Rows.Skip(skip)).ToList(),
                        RowPages = above.RowPages is { } a && table.RowPages is { } b ? a.Concat(b.Skip(skip)).ToList() : null,
                    };
                }
                else blocks.Add(block);
                continue;
            }

            var group = (TextGroup)item;
            var text = DotLeader().Replace(group.Text, "");
            if (text.Length == 0) continue;

            int last = blocks.FindLastIndex(b => b is not Footnote);
            if (group.Bullet is { } bullet)
            {
                blocks.Add(new ListItem(text, group.Indent > 0 ? 1 : 0, bullet.Ordered, group.MarkerText) { Page = group.Page });
            }
            else if (style.HeadingLevel(group) is { } level)
            {
                // A bold line such as "Madde 5/A – (Ek: ...)" is a label plus the article's opening words
                if (!group.Centered && LabelAndRest().Match(text) is { Success: true } m && TextGroup.Label(m.Groups[1].Value, false) is { } label)
                {
                    blocks.Add(new Heading(style.LabelLevel, label) { Page = group.Page });
                    blocks.Add(new Paragraph(text) { Page = group.Page });
                }
                else blocks.Add(new Heading(level, text) { Page = group.Page });
            }
            else if (last >= 0 && ContinuesOnNextPage(blocks[last], group, text) is { } joined)
            {
                blocks[last] = joined;
            }
            else
            {
                if (group.RunInHeading is { } label) blocks.Add(new Heading(style.LabelLevel, label) { Page = group.Page });
                blocks.Add(new Paragraph(text) { Page = group.Page });
            }
        }
        return NestLetteredItems(FlattenListDepth(blocks));
    }

    /// <summary>"a)" items that follow a "1." item belong under it, as clauses of that paragraph.</summary>
    private static List<Block> NestLetteredItems(List<Block> blocks)
    {
        ListItem? numbered = null;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not ListItem { Marker: { } marker } item) { if (blocks[i] is not Footnote) numbered = null; continue; }
            if (NumberedMarker().IsMatch(marker)) numbered = item;
            else if (numbered != null && LetteredMarker().IsMatch(marker) && item.Depth <= numbered.Depth)
                blocks[i] = item with { Depth = numbered.Depth + 1 };
        }
        return blocks;
    }

    [GeneratedRegex(@"^\(?\d{1,3}[.)]$")]
    private static partial Regex NumberedMarker();

    [GeneratedRegex(@"^\(?(\p{Ll}|[ivx]{2,4})[.)]$")]
    private static partial Regex LetteredMarker();

    /// <summary>
    /// A table that follows another with nothing in between and the same columns carries it on, usually past a page
    /// break; a repeated header row is dropped.
    /// </summary>
    private static bool Continues(Table above, Table next) =>
        next.Rows.Count > 0 && above.ColumnCount == next.ColumnCount && next.Page >= above.Page;

    private static bool SameRow(IReadOnlyList<string> a, IReadOnlyList<string> b) => a.SequenceEqual(b);

    /// <summary>
    /// Endnotes: "(12)" opening a line starts note 12 and a small raised "(12)" in the text refers to it. A reference
    /// whose note was found becomes [^12]; anything else is written back as "(12)".
    /// </summary>
    private static List<Block> ResolveEndnotes(List<Block> blocks, HashSet<string> used)
    {
        const char start = Footnotes.EndnoteStart, reference = Footnotes.EndnoteRef, end = Footnotes.EndnoteEnd;
        if (!blocks.Any(b => BlockText(b) is { } s && s.IndexOfAny(new[] { start, reference }) >= 0)) return blocks;

        // Notes that follow each other can share a paragraph; each starts at its own placeholder
        var split = new List<Block>();
        foreach (var block in blocks)
        {
            if (block is Paragraph p && p.Text.Contains(start))
            {
                var parts = p.Text.Split(start, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    var text = (i > 0 || p.Text[0] == start) ? start + parts[i] : parts[i];
                    if (text.Trim().Length > 0) split.Add(new Paragraph(text.Trim()) { Page = p.Page });
                }
            }
            else split.Add(block);
        }

        // A note counts when the text refers to it or when it belongs to a numbered run of at least three
        var candidates = split.Select(b => BlockText(b) is { } s && s.Length > 0 && s[0] == start && EndnoteMark().Match(s) is { Success: true, Index: 0 } m
            ? int.Parse(m.Groups["n"].Value) : (int?)null).ToList();
        var referenced = split.SelectMany(b => EndnoteMark().Matches(BlockText(b) ?? "")).Where(m => m.Groups["k"].Value[0] == reference)
            .Select(m => int.Parse(m.Groups["n"].Value)).ToHashSet();
        var numbers = candidates.OfType<int>().ToHashSet();
        var labels = new Dictionary<string, string>();
        foreach (var n in numbers.Where(n => referenced.Contains(n) || (numbers.Contains(n - 1) && numbers.Contains(n + 1))
            || (numbers.Contains(n + 1) && numbers.Contains(n + 2)) || (numbers.Contains(n - 1) && numbers.Contains(n - 2))))
            labels[n.ToString()] = used.Contains(n.ToString()) ? "e" + n : n.ToString();

        string Fix(string s) => EndnoteMark().Replace(s, m =>
            labels.TryGetValue(m.Groups["n"].Value, out var label) ? $"[^{label}]" : m.Groups["raw"].Value);

        var result = new List<Block>();
        foreach (var block in split)
        {
            if (BlockText(block) is { } s && block is Paragraph or ListItem && EndnoteMark().Match(s) is { Success: true, Index: 0 } m
                && m.Groups["k"].Value[0] == start && labels.TryGetValue(m.Groups["n"].Value, out var label) && !result.OfType<Footnote>().Any(f => f.Label == label))
            {
                result.Add(new Footnote(label, Fix(s[m.Length..].Trim())) { Page = block.Page });
                continue;
            }

            // A note's own later lines and clauses run on until the next note or heading
            if (result.Count > 0 && result[^1] is Footnote note && labels.ContainsValue(note.Label) && block.Page - note.Page <= 1
                && block is Paragraph or ListItem && BlockText(block) is { } more && !more.StartsWith(start))
            {
                var piece = block is ListItem item && item.Marker != null ? item.Marker + " " + Fix(more) : Fix(more);
                result[^1] = note with { Text = char.IsLower(piece[0]) ? JoinText(note.Text, piece) : note.Text + " " + piece };
                continue;
            }
            result.Add(block switch
            {
                Paragraph p => p with { Text = Fix(p.Text) },
                ListItem li => li with { Text = Fix(li.Text) },
                Heading h => h with { Text = Fix(h.Text) },
                Footnote f => f with { Text = Fix(f.Text) },
                Table t => t with { Rows = t.Rows.Select(r => (IReadOnlyList<string>)r.Select(Fix).ToList()).ToList() },
                _ => block,
            });
        }
        return result;
    }

    /// <summary>
    /// Legal texts and long reports nest their divisions: "BİRİNCİ KİTAP", "İKİNCİ KISIM", "ÜÇÜNCÜ BÖLÜM" or "PART II",
    /// all set in the same type. The division words rank in the order they first appear, everything else moves below them,
    /// and a division whose name sits on the next line takes it in.
    /// </summary>
    private static List<Block> Divisions(List<Block> blocks)
    {
        string? Word(Block b) => b switch
        {
            Heading h => DivisionWord(h.Text),
            Paragraph p when p.Text.Length <= 120 && !p.Text.EndsWith('.') => DivisionWord(p.Text),
            _ => null,
        };

        var words = blocks.Select(Word).ToList();
        var ranks = new List<string>();
        foreach (var w in words.OfType<string>())
            if (!ranks.Contains(w) && words.Count(x => x == w) >= 2 && blocks.Where((b, i) => words[i] == w).Any(b => b is Heading)) ranks.Add(w);
        if (ranks.Count < 2) return blocks;

        int first = words.FindIndex(w => w != null && ranks.Contains(w));
        int top = blocks.Take(first).OfType<Heading>().Any() ? 2 : 1;
        int below = Math.Min(top + ranks.Count, 6);

        var result = new List<Block>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (words[i] is { } w && ranks.Contains(w))
            {
                var text = Inline.StripEmphasis(BlockText(block)!);
                // "DÖRDÜNCÜ AYIRIM" then "Diğer Hükümler": the name of the division is the heading that follows
                if (DivisionWord(text) is not null && OnlyDivision().IsMatch(text) && i + 1 < blocks.Count
                    && blocks[i + 1] is Heading next && Word(next) == null && !next.Text.StartsWith("Madde", StringComparison.OrdinalIgnoreCase))
                {
                    text += " " + next.Text;
                    i++;
                }
                result.Add(new Heading(Math.Min(top + ranks.IndexOf(w), 6), text) { Page = block.Page });
            }
            else if (block is Heading h && i > first && h.Level < below) result.Add(h with { Level = below });
            else if (block is Heading title && i < first) result.Add(title with { Level = 1 });
            else result.Add(block);
        }
        return result;
    }

    /// <summary>The division word of a heading such as "İKİNCİ KISIM Genel Hükümler" or "PART II", in upper case.</summary>
    private static string? DivisionWord(string text)
    {
        var m = DivisionHeading().Match(Inline.StripEmphasis(text));
        if (!m.Success) return null;
        return (m.Groups["a"].Success ? m.Groups["a"] : m.Groups["b"]).Value.ToUpperInvariant();
    }

    [GeneratedRegex(@"^(\p{Lu}+(İNCİ|INCI|UNCU|ÜNCÜ|NCİ|NCI|NCU|NCÜ)|FIRST|SECOND|THIRD|FOURTH|FIFTH|SIXTH|SEVENTH|EIGHTH|NINTH|TENTH)\s+(?<a>\p{Lu}{3,})\b(?![\p{Ll}])|^(?<b>PART|TITLE|BOOK|CHAPTER|SECTION|DIVISION)\s+([IVXLC]+|ONE|TWO|THREE|FOUR|FIVE|SIX|SEVEN|EIGHT|NINE|TEN)\b")]
    private static partial Regex DivisionHeading();

    [GeneratedRegex(@"^\S+\s+\S+$")]
    private static partial Regex OnlyDivision();

    private static string? BlockText(Block block) => block switch
    {
        Paragraph p => p.Text,
        ListItem li => li.Text,
        Heading h => h.Text,
        Footnote f => f.Text,
        Table t => string.Concat(t.Rows.SelectMany(r => r)),
        _ => null,
    };

    [GeneratedRegex(@"(?<k>[\uE000\uE001])(?<raw>\(?(?<n>\d+)\)?)\uE002")]
    private static partial Regex EndnoteMark();

    /// <summary>A list whose items are all indented one step has no outer level to sit under.</summary>
    private static List<Block> FlattenListDepth(List<Block> blocks)
    {
        for (int start = 0; start < blocks.Count; start++)
        {
            if (blocks[start] is not ListItem) continue;
            int end = start;
            while (end < blocks.Count && blocks[end] is ListItem) end++;
            int min = blocks.Skip(start).Take(end - start).Cast<ListItem>().Min(i => i.Depth);
            for (int i = start; i < end && min > 0; i++)
                blocks[i] = (ListItem)blocks[i] with { Depth = ((ListItem)blocks[i]).Depth - min };
            start = end;
        }
        return blocks;
    }

    /// <summary>Text cut by a page break: the block before ends mid-sentence and this one starts in lower case.</summary>
    private static Block? ContinuesOnNextPage(Block previous, TextGroup next, string text)
    {
        if (previous.Page >= next.Page || !char.IsLower(text[0]) || next.Bullet != null) return null;
        return previous switch
        {
            Paragraph p when !SentenceEnd().IsMatch(p.Text) => p with { Text = JoinText(p.Text, text) },
            ListItem li when !SentenceEnd().IsMatch(li.Text) => li with { Text = JoinText(li.Text, text) },
            _ => null,
        };
    }

    internal static string JoinText(string left, string right)
    {
        // "infor-" + "mation" becomes "information"
        if (left.EndsWith('-') && left.Length > 1 && char.IsLetter(left[^2]) && right.Length > 0 && char.IsLower(right[0]))
            return left[..^1] + right;
        return left + " " + right;
    }

    [GeneratedRegex(@"^\s*(page\s*)?[-–(]?\s*\d{1,4}\s*[-–)]?\s*((of|/)\s*\d{1,4})?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();

    [GeneratedRegex(@"^(.{1,60}?)\s*[–\u2014-]\s*(?=[\p{L}(\d])(\S.*)$")]
    private static partial Regex LabelAndRest();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>Table-of-contents leaders: "Overview ........ 12".</summary>
    [GeneratedRegex(@"\s*(\.\s?){4,}\s*\d*\s*$")]
    private static partial Regex DotLeader();

    [GeneratedRegex(@"[.!?:;""')\]]\s*$")]
    private static partial Regex SentenceEnd();

    private sealed record PageText(int Number, double Height, List<Line> Lines, List<TableDetector.Found> Ruled, List<Placed> Pictures,
        List<Block> Recognized, List<Footnotes.Note> Notes, string? ContinuedNote);

    /// <summary>A table or picture with the height it starts at, for placing it among the text.</summary>
    private sealed record Placed(Block Block, double Top);
}
