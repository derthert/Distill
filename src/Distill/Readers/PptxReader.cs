using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace Distill.Readers;

internal static class PptxReader
{
    public static DistilledDocument Read(Stream stream, DistillOptions options)
    {
        using var doc = PresentationDocument.Open(stream, false);
        var presentation = doc.PresentationPart ?? throw new DistillException("The file has no slides.");
        var blocks = new List<Block>();
        var images = new ImageStore(options.ExtractImages);
        int number = 0;

        foreach (var slideId in presentation.Presentation?.SlideIdList?.Elements<P.SlideId>() ?? Enumerable.Empty<P.SlideId>())
        {
            if (slideId.RelationshipId?.Value is not { } rel || presentation.GetPartById(rel) is not SlidePart slide) continue;
            number++;
            if (slide.Slide?.Show?.Value == false) continue;
            ReadSlide(slide, number, options, images, blocks);
        }
        return new DistilledDocument(SourceFormat.Pptx, blocks, number, images.Images);
    }

    private static void ReadSlide(SlidePart slide, int number, DistillOptions options, ImageStore images, List<Block> blocks)
    {
        var tree = slide.Slide?.CommonSlideData?.ShapeTree;
        if (tree == null) return;

        var shapes = tree.Descendants<P.Shape>().ToList();
        var title = shapes.FirstOrDefault(s => IsTitle(PlaceholderType(s)));
        var titleText = title?.TextBody is { } tb ? Inline.Normalize(string.Join(" ", tb.Elements<A.Paragraph>().Select(ParagraphText))) : "";

        blocks.Add(new Heading(2, titleText.Length > 0 ? titleText : $"Slide {number}") { Page = number });

        foreach (var element in tree.Descendants().Where(e => e is P.Shape or P.GraphicFrame or P.Picture))
        {
            if (element is P.Picture picture && ReadPicture(picture, slide, number, images) is { } image) blocks.Add(image);
            if (element is P.Shape shape && shape != title) ReadShape(shape, number, blocks);
            if (element is P.GraphicFrame frame && frame.Descendants<A.Table>().FirstOrDefault() is { } table) ReadTable(table, number, blocks);
        }

        if (options.IncludeSlideNotes && Notes(slide) is { Length: > 0 } notes)
            blocks.Add(new Quote("**Notes:** " + notes) { Page = number });
    }

    private static void ReadShape(P.Shape shape, int number, List<Block> blocks)
    {
        var type = PlaceholderType(shape);
        if (type is P.PlaceholderValues t && (t == P.PlaceholderValues.DateAndTime || t == P.PlaceholderValues.Footer || t == P.PlaceholderValues.SlideNumber || t == P.PlaceholderValues.Header)) return;

        // Body placeholders hold bullet points; free text boxes hold plain paragraphs
        bool bulleted = IsPlaceholder(shape) && type != P.PlaceholderValues.SubTitle;
        foreach (var paragraph in shape.TextBody?.Elements<A.Paragraph>() ?? Enumerable.Empty<A.Paragraph>())
        {
            var text = Inline.Normalize(ParagraphText(paragraph));
            if (text.Length == 0) continue;

            var props = paragraph.ParagraphProperties;
            bool hasBullet = props?.GetFirstChild<A.CharacterBullet>() != null || props?.GetFirstChild<A.AutoNumberedBullet>() != null;
            bool noBullet = props?.GetFirstChild<A.NoBullet>() != null;

            if ((bulleted && !noBullet) || hasBullet)
                blocks.Add(new ListItem(text, props?.Level?.Value ?? 0, props?.GetFirstChild<A.AutoNumberedBullet>() != null) { Page = number });
            else
                blocks.Add(new Paragraph(text) { Page = number });
        }
    }

    private static Image? ReadPicture(P.Picture picture, SlidePart slide, int number, ImageStore images)
    {
        if (!images.Enabled) return null;
        var id = picture.BlipFill?.Blip?.Embed?.Value;
        if (id == null || slide.GetPartById(id) is not ImagePart part) return null;

        using var stream = part.GetStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var name = images.Add(buffer.ToArray(), part.ContentType, number);
        var alt = picture.NonVisualPictureProperties?.NonVisualDrawingProperties?.Description?.Value ?? "";
        return name == null ? null : new Image(alt, name) { Page = number };
    }

    private static void ReadTable(A.Table table, int number, List<Block> blocks)
    {
        var rows = table.Elements<A.TableRow>()
            .Select(r => (IReadOnlyList<string>)r.Elements<A.TableCell>()
                .Select(c => Inline.Normalize(string.Join(" ", c.Descendants<A.Paragraph>().Select(ParagraphText))))
                .ToList())
            .Where(r => r.Any(c => c.Length > 0))
            .ToList();
        if (rows.Count > 0) blocks.Add(new Table(rows) { Page = number });
    }

    private static string Notes(SlidePart slide)
    {
        var shapes = slide.NotesSlidePart?.NotesSlide?.CommonSlideData?.ShapeTree?.Descendants<P.Shape>() ?? Enumerable.Empty<P.Shape>();
        var body = shapes.Where(s => PlaceholderType(s) == P.PlaceholderValues.Body);
        return Inline.Normalize(string.Join(" ", body.SelectMany(s => s.TextBody?.Elements<A.Paragraph>() ?? Enumerable.Empty<A.Paragraph>()).Select(ParagraphText)));
    }

    private static string ParagraphText(A.Paragraph paragraph)
    {
        var spans = new List<Inline.Span>();
        foreach (var child in paragraph.ChildElements)
        {
            if (child is A.Run run)
            {
                var rp = run.RunProperties;
                var url = rp?.GetFirstChild<A.HyperlinkOnClick>()?.Id?.Value is { } id ? LinkTarget(run, id) : null;
                var text = run.Text?.Text ?? "";
                spans.Add(url != null
                    ? new Inline.Span(Inline.Link(text, url), Raw: true)
                    : new Inline.Span(text, rp?.Bold?.Value == true, rp?.Italic?.Value == true));
            }
            else if (child is A.Break) spans.Add(new Inline.Span(" "));
            else if (child is A.Field field) spans.Add(new Inline.Span(field.Text?.Text ?? ""));
        }
        return Inline.Render(spans);
    }

    private static string? LinkTarget(OpenXmlElement element, string id)
    {
        var part = element.Ancestors<P.Slide>().FirstOrDefault()?.SlidePart;
        return part?.HyperlinkRelationships.FirstOrDefault(r => r.Id == id)?.Uri.ToString();
    }

    private static bool IsPlaceholder(P.Shape shape) =>
        shape.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape != null;

    private static P.PlaceholderValues? PlaceholderType(P.Shape shape)
    {
        var placeholder = shape.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape;
        if (placeholder == null) return null;
        return placeholder.Type?.Value ?? P.PlaceholderValues.Body;
    }

    private static bool IsTitle(P.PlaceholderValues? type) =>
        type == P.PlaceholderValues.Title || type == P.PlaceholderValues.CenteredTitle;
}
