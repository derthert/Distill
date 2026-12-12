using System.IO.Compression;
using System.Xml.Linq;

namespace Distill.Readers;

/// <summary>OpenDocument text (LibreOffice, Google Docs export): content.xml inside a zip.</summary>
internal sealed class OdtReader
{
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    private readonly Dictionary<string, (bool Bold, bool Italic)> _textStyles = new();
    private readonly HashSet<string> _numberedLists = new();
    private readonly List<Block> _blocks = new();

    public static DistilledDocument Read(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var content = Load(zip, "content.xml") ?? throw new DistillException("The file has no content.xml.");

        var reader = new OdtReader();
        reader.ReadStyles(content);
        if (Load(zip, "styles.xml") is { } styles) reader.ReadStyles(styles);

        var body = content.Descendants(Office + "text").FirstOrDefault();
        if (body != null) reader.ReadContainer(body);
        return new DistilledDocument(SourceFormat.Odt, reader._blocks);
    }

    private void ReadStyles(XDocument doc)
    {
        foreach (var style in doc.Descendants(Style + "style"))
        {
            var name = style.Attribute(Style + "name")?.Value;
            var props = style.Element(Style + "text-properties");
            if (name == null || props == null) continue;
            _textStyles.TryAdd(name, (props.Attribute(Fo + "font-weight")?.Value == "bold", props.Attribute(Fo + "font-style")?.Value == "italic"));
        }
        foreach (var list in doc.Descendants(Text + "list-style"))
            if (list.Attribute(Style + "name")?.Value is { } name && list.Elements().FirstOrDefault()?.Name.LocalName == "list-level-style-number")
                _numberedLists.Add(name);
    }

    private void ReadContainer(XElement container)
    {
        foreach (var element in container.Elements())
        {
            if (element.Name == Text + "h")
            {
                int level = int.TryParse(element.Attribute(Text + "outline-level")?.Value, out var l) ? l : 1;
                Add(new Heading(Math.Clamp(level, 1, 6), Inline.StripEmphasis(InlineText(element))));
            }
            else if (element.Name == Text + "p")
                Add(new Paragraph(InlineText(element)));
            else if (element.Name == Text + "list")
                ReadList(element, 0, _numberedLists.Contains(element.Attribute(Text + "style-name")?.Value ?? ""));
            else if (element.Name == TableNs + "table")
                ReadTable(element);
            else if (element.Name == Text + "section" || element.Name == Text + "index-body")
                ReadContainer(element);
        }
    }

    private void ReadList(XElement list, int depth, bool ordered)
    {
        foreach (var item in list.Elements().Where(e => e.Name == Text + "list-item" || e.Name == Text + "list-header"))
        {
            foreach (var child in item.Elements())
            {
                if (child.Name == Text + "list") ReadList(child, depth + 1, ordered);
                else if (child.Name == Text + "p" || child.Name == Text + "h")
                {
                    var text = Inline.Normalize(InlineText(child));
                    if (text.Length > 0) _blocks.Add(new ListItem(text, depth, ordered));
                }
            }
        }
    }

    private void ReadTable(XElement table)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in table.Descendants(TableNs + "table-row"))
        {
            var cells = new List<string>();
            foreach (var cell in row.Elements().Where(e => e.Name == TableNs + "table-cell" || e.Name == TableNs + "covered-table-cell"))
            {
                int repeat = int.TryParse(cell.Attribute(TableNs + "number-columns-repeated")?.Value, out var n) ? Math.Min(n, 64) : 1;
                var text = Inline.Normalize(string.Join(" ", cell.Elements(Text + "p").Select(InlineText)));
                for (int i = 0; i < repeat; i++) cells.Add(text);
            }
            if (cells.Any(c => c.Length > 0)) rows.Add(cells);
        }
        if (rows.Count == 0) return;
        int width = rows.Max(r => r.ToList().FindLastIndex(c => c.Length > 0)) + 1;
        _blocks.Add(new Table(rows.Select(r => (IReadOnlyList<string>)r.Take(width).ToList()).ToList()));
    }

    private string InlineText(XElement element)
    {
        var spans = new List<Inline.Span>();
        Collect(element, false, false, spans);
        return Inline.Render(spans);
    }

    private void Collect(XElement element, bool bold, bool italic, List<Inline.Span> spans)
    {
        foreach (var node in element.Nodes())
        {
            if (node is XText text) { spans.Add(new Inline.Span(text.Value, bold, italic)); continue; }
            if (node is not XElement child) continue;

            var name = child.Name;
            if (name == Text + "s") spans.Add(new Inline.Span(" "));
            else if (name == Text + "tab" || name == Text + "line-break") spans.Add(new Inline.Span(" "));
            else if (name == Text + "note" || name == Text + "bookmark-start" || name == Text + "soft-page-break") continue;
            else if (name == Text + "a")
            {
                var inner = new List<Inline.Span>();
                Collect(child, false, false, inner);
                spans.Add(new Inline.Span(Inline.Link(Inline.Render(inner), child.Attribute(XLink + "href")?.Value), Raw: true));
            }
            else if (name == Text + "span")
            {
                var style = _textStyles.GetValueOrDefault(child.Attribute(Text + "style-name")?.Value ?? "");
                Collect(child, bold || style.Bold, italic || style.Italic, spans);
            }
            else Collect(child, bold, italic, spans);
        }
    }

    private void Add(Block block)
    {
        block = block switch
        {
            Heading h => h with { Text = Inline.Normalize(h.Text) },
            Paragraph p => p with { Text = Inline.Normalize(p.Text) },
            _ => block,
        };
        if (block is Heading { Text.Length: 0 } or Paragraph { Text.Length: 0 }) return;
        _blocks.Add(block);
    }

    private static XDocument? Load(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
