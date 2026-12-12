using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Distill.Readers;

internal sealed class HtmlReader
{
    private static readonly HashSet<string> InlineTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "bdi", "bdo", "br", "cite", "code", "data", "dfn", "em", "i", "img", "kbd", "label",
        "mark", "q", "s", "samp", "small", "span", "strong", "sub", "sup", "time", "u", "var", "wbr", "del", "ins",
    };

    private readonly List<Block> _blocks = new();
    private readonly List<Inline.Span> _pending = new();

    public static DistilledDocument Read(Stream stream, DistillOptions options) => Read(TextReaders.ReadAll(stream), options);

    public static DistilledDocument Read(string html, DistillOptions options)
    {
        var doc = new HtmlParser().ParseDocument(html);
        foreach (var junk in doc.QuerySelectorAll("script, style, noscript, template, svg, canvas, iframe, form, button, select, [hidden], [aria-hidden=true], a.headerlink, a.anchor, a.anchorjs-link, a.heading-anchor").ToList())
            junk.Remove();

        IElement root = doc.Body ?? doc.DocumentElement;
        if (options.HtmlMainContentOnly)
        {
            var main = doc.QuerySelector("main, [role=main]") ?? doc.QuerySelector("article");
            // Page-level header and footer are chrome; inside an article they hold its title
            var chrome = main == null ? "nav, aside, header, footer, [role=navigation], [role=banner], [role=contentinfo]" : "nav, aside, [role=navigation]";
            root = main ?? root;
            foreach (var element in root.QuerySelectorAll(chrome).ToList()) element.Remove();
        }

        var reader = new HtmlReader();
        reader.ReadBlock(root);
        reader.FlushPending();
        return new DistilledDocument(SourceFormat.Html, reader._blocks);
    }

    private void ReadBlock(INode parent)
    {
        foreach (var node in parent.ChildNodes)
        {
            if (node is IText text) { _pending.Add(new Inline.Span(text.Data)); continue; }
            if (node is not IElement element) continue;

            if (InlineTags.Contains(element.LocalName))
            {
                _pending.Add(new Inline.Span(InlineText(element), Raw: true));
                continue;
            }

            FlushPending();
            switch (element.LocalName)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Add(new Heading(element.LocalName[1] - '0', Inline.StripEmphasis(InlineText(element))));
                    break;
                case "p":
                    Add(new Paragraph(InlineText(element)));
                    break;
                case "ul" or "ol":
                    ReadList(element, 0);
                    break;
                case "table":
                    ReadTable((IHtmlTableElement)element);
                    break;
                case "pre":
                    _blocks.Add(new CodeBlock(element.TextContent.Trim('\n'), CodeLanguage(element)));
                    break;
                case "blockquote":
                    Add(new Quote(InlineText(element)));
                    break;
                case "dt":
                    Add(new Paragraph(Inline.Wrap(InlineText(element), "**")));
                    break;
                case "figcaption":
                    Add(new Paragraph(Inline.Wrap(InlineText(element), "*")));
                    break;
                case "hr":
                    break;
                default:
                    ReadBlock(element);
                    FlushPending();
                    break;
            }
        }
    }

    private void ReadList(IElement list, int depth)
    {
        bool ordered = list.LocalName == "ol";
        foreach (var item in list.Children.Where(c => c.LocalName == "li"))
        {
            var spans = item.ChildNodes.Where(n => n is not IElement { LocalName: "ul" or "ol" }).Select(n => new Inline.Span(InlineText(n), Raw: true));
            var text = Inline.Normalize(Inline.Render(spans));
            if (text.Length > 0) _blocks.Add(new ListItem(text, depth, ordered));
            foreach (var nested in item.Children.Where(c => c.LocalName is "ul" or "ol")) ReadList(nested, depth + 1);
        }
    }

    private void ReadTable(IHtmlTableElement table)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in table.Rows)
        {
            var cells = new List<string>();
            foreach (var cell in row.Cells)
            {
                cells.Add(InlineText(cell));
                for (int i = 1; i < cell.ColumnSpan; i++) cells.Add("");
            }
            if (cells.Any(c => c.Length > 0)) rows.Add(cells);
        }

        // Layout tables with a single column are read as ordinary content
        if (rows.Count == 0 || rows.Max(r => r.Count) == 1)
        {
            foreach (var cell in table.Rows.SelectMany(r => r.Cells)) { ReadBlock(cell); FlushPending(); }
            return;
        }
        _blocks.Add(new Table(rows));
    }

    private static string InlineText(INode node)
    {
        if (node is IText text) return text.Data;
        if (node is not IElement element) return "";

        string Children() => string.Concat(element.ChildNodes.Select(InlineText));

        var result = element.LocalName switch
        {
            "strong" or "b" => Inline.Wrap(Children(), "**"),
            "em" or "i" => Inline.Wrap(Children(), "*"),
            "code" or "kbd" or "samp" => "`" + element.TextContent + "`",
            "a" => Inline.Link(Children(), element.GetAttribute("href")),
            "img" => Image(element),
            "br" => " ",
            "del" or "s" => Inline.Wrap(Children(), "~~"),
            _ => Children(),
        };
        // Block elements nested in inline context still need a word boundary
        return InlineTags.Contains(element.LocalName) ? result : " " + result + " ";
    }

    private static string Image(IElement image)
    {
        var alt = Inline.Normalize(image.GetAttribute("alt") ?? "");
        var src = image.GetAttribute("src");
        if (alt.Length == 0) return "";
        return src == null || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? alt : $"![{alt}]({src})";
    }

    private static string? CodeLanguage(IElement pre)
    {
        var classes = (pre.ClassName ?? "") + " " + (pre.QuerySelector("code")?.ClassName ?? "");
        return classes.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.StartsWith("language-") ? c[9..] : c.StartsWith("lang-") ? c[5..] : null)
            .FirstOrDefault(c => c != null);
    }

    private void Add(Block block)
    {
        if (block is Heading { Text.Length: 0 }) return;
        block = block switch
        {
            Heading h => h with { Text = Inline.Normalize(h.Text) },
            Paragraph p => p with { Text = Inline.Normalize(p.Text) },
            Quote q => q with { Text = Inline.Normalize(q.Text) },
            _ => block,
        };
        if (block is Paragraph { Text.Length: 0 } or Quote { Text.Length: 0 } or Heading { Text.Length: 0 }) return;
        _blocks.Add(block);
    }

    private void FlushPending()
    {
        if (_pending.Count == 0) return;
        Add(new Paragraph(Inline.Render(_pending)));
        _pending.Clear();
    }
}
