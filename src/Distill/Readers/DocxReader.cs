using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Distill.Readers;

internal sealed class DocxReader
{
    private readonly MainDocumentPart _main;
    private readonly Dictionary<string, W.Style> _styles;
    private readonly bool _usesTitleStyle;
    private readonly ImageStore _images;

    private DocxReader(MainDocumentPart main, ImageStore images)
    {
        _main = main;
        _images = images;
        _styles = main.StyleDefinitionsPart?.Styles?.Elements<W.Style>()
            .Where(s => s.StyleId?.Value != null)
            .GroupBy(s => s.StyleId!.Value!)
            .ToDictionary(g => g.Key, g => g.First()) ?? new();
        _usesTitleStyle = main.Document?.Body?.Descendants<W.ParagraphStyleId>()
            .Any(id => StyleName(id.Val?.Value) == "title") ?? false;
    }

    public static DistilledDocument Read(Stream stream, DistillOptions options)
    {
        using var doc = WordprocessingDocument.Open(stream, false);
        var main = doc.MainDocumentPart ?? throw new DistillException("The file has no document body.");
        var images = new ImageStore(options.ExtractImages);
        var reader = new DocxReader(main, images);
        var blocks = new List<Block>();
        foreach (var element in main.Document?.Body?.ChildElements ?? Enumerable.Empty<OpenXmlElement>())
            reader.ReadElement(element, blocks);
        return new DistilledDocument(SourceFormat.Docx, blocks, images: images.Images);
    }

    private void ReadElement(OpenXmlElement element, List<Block> blocks)
    {
        switch (element)
        {
            case W.Paragraph p:
                if (ReadParagraph(p) is { } block) blocks.Add(block);
                break;
            case W.Table t:
                ReadTable(t, blocks);
                break;
            case W.SdtBlock sdt:
                foreach (var child in sdt.SdtContentBlock?.ChildElements ?? Enumerable.Empty<OpenXmlElement>())
                    ReadElement(child, blocks);
                break;
        }
    }

    private Block? ReadParagraph(W.Paragraph p)
    {
        var text = Inline.Normalize(InlineText(p));
        if (text.Length == 0) return null;

        var props = p.ParagraphProperties;
        var styleId = props?.ParagraphStyleId?.Val?.Value;

        if (HeadingLevel(styleId, props) is { } level) return new Heading(level, Inline.StripEmphasis(text));

        var numbering = props?.NumberingProperties ?? StyleChain(styleId).Select(s => s.StyleParagraphProperties?.NumberingProperties).FirstOrDefault(n => n != null);
        if (numbering?.NumberingId?.Val?.Value is int numId && numId != 0)
        {
            int depth = numbering.NumberingLevelReference?.Val?.Value ?? 0;
            return new ListItem(text, depth, IsOrdered(numId, depth));
        }

        var name = StyleName(styleId);
        if (name != null && (name.Contains("quote") || name.Contains("citation"))) return new Quote(text);
        return new Paragraph(text);
    }

    private int? HeadingLevel(string? styleId, W.ParagraphProperties? props)
    {
        int shift = _usesTitleStyle ? 1 : 0;
        foreach (var style in StyleChain(styleId))
        {
            var name = style.StyleName?.Val?.Value?.ToLowerInvariant() ?? "";
            if (name == "title") return 1;
            if (name.StartsWith("heading ") && int.TryParse(name[8..], out var n)) return Math.Min(n + shift, 6);
            if (style.StyleParagraphProperties?.OutlineLevel?.Val?.Value is int outline && outline < 9) return Math.Min(outline + 1 + shift, 6);
        }
        if (props?.OutlineLevel?.Val?.Value is int direct && direct < 9) return Math.Min(direct + 1 + shift, 6);
        return null;
    }

    private IEnumerable<W.Style> StyleChain(string? styleId)
    {
        for (int i = 0; i < 8 && styleId != null && _styles.TryGetValue(styleId, out var style); i++)
        {
            yield return style;
            styleId = style.BasedOn?.Val?.Value;
        }
    }

    private string? StyleName(string? styleId) =>
        styleId != null && _styles.TryGetValue(styleId, out var s) ? s.StyleName?.Val?.Value?.ToLowerInvariant() : null;

    private bool IsOrdered(int numId, int depth)
    {
        var numbering = _main.NumberingDefinitionsPart?.Numbering;
        var instance = numbering?.Elements<W.NumberingInstance>().FirstOrDefault(n => n.NumberID?.Value == numId);
        var abstractId = instance?.AbstractNumId?.Val?.Value;
        var level = numbering?.Elements<W.AbstractNum>()
            .FirstOrDefault(a => a.AbstractNumberId?.Value == abstractId)?
            .Elements<W.Level>().FirstOrDefault(l => l.LevelIndex?.Value == depth);
        var format = level?.NumberingFormat?.Val;
        return format != null && format.Value != W.NumberFormatValues.Bullet && format.Value != W.NumberFormatValues.None;
    }

    private void ReadTable(W.Table table, List<Block> blocks)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in table.Elements<W.TableRow>())
        {
            var cells = new List<string>();
            foreach (var cell in row.Elements<W.TableCell>())
            {
                cells.Add(Inline.Normalize(string.Join(" ", cell.Elements<W.Paragraph>().Select(InlineText))));
                int span = cell.TableCellProperties?.GridSpan?.Val?.Value ?? 1;
                for (int i = 1; i < span; i++) cells.Add("");
            }
            if (cells.Any(c => c.Length > 0)) rows.Add(cells);
        }

        // One-column tables are layout boxes, not data
        if (rows.Count > 0 && rows.Max(r => r.Count) == 1)
            blocks.AddRange(rows.Select(r => new Paragraph(r[0])));
        else if (rows.Count > 0)
            blocks.Add(new Table(rows));
    }

    private string InlineText(OpenXmlElement parent)
    {
        var spans = new List<Inline.Span>();
        Collect(parent, spans);
        return Inline.Render(spans);
    }

    private void Collect(OpenXmlElement parent, List<Inline.Span> spans)
    {
        foreach (var child in parent.ChildElements)
        {
            switch (child)
            {
                case W.Run run:
                    var rp = run.RunProperties;
                    spans.Add(new Inline.Span(RunText(run), IsOn(rp?.Bold), IsOn(rp?.Italic)));
                    foreach (var drawing in run.Elements<W.Drawing>())
                        if (Picture(drawing) is { } inRun) spans.Add(new Inline.Span(inRun, Raw: true));
                    break;
                case W.Hyperlink link:
                    var inner = new List<Inline.Span>();
                    Collect(link, inner);
                    var url = link.Id?.Value is { } id ? _main.HyperlinkRelationships.FirstOrDefault(r => r.Id == id)?.Uri.ToString() : null;
                    spans.Add(new Inline.Span(Inline.Link(Inline.Render(inner), url), Raw: true));
                    break;
                case W.Drawing drawing:
                    if (Picture(drawing) is { } picture) spans.Add(new Inline.Span(picture, Raw: true));
                    break;
                case W.DeletedRun:
                case W.ParagraphProperties:
                    break;
                default:
                    Collect(child, spans);
                    break;
            }
        }
    }

    private string? Picture(W.Drawing drawing)
    {
        if (!_images.Enabled) return null;
        var id = drawing.Descendants<A.Blip>().FirstOrDefault()?.Embed?.Value;
        if (id == null || _main.GetPartById(id) is not ImagePart part) return null;

        using var stream = part.GetStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var name = _images.Add(buffer.ToArray(), part.ContentType, null);
        var props = drawing.Descendants<DW.DocProperties>().FirstOrDefault();
        var alt = props?.Description?.Value ?? props?.Title?.Value ?? "";
        return name == null ? null : MarkdownWriter.Write(new Image(alt, name)).Trim();
    }

    private static string RunText(W.Run run) => string.Concat(run.ChildElements.Select(c => c switch
    {
        W.Text t => t.Text,
        W.TabChar or W.Break or W.CarriageReturn => " ",
        W.NoBreakHyphen => "-",
        _ => "",
    }));

    private static bool IsOn(W.OnOffType? flag) => flag != null && (flag.Val == null || flag.Val.Value);
}
