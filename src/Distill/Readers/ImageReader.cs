namespace Distill.Readers;

/// <summary>Standalone pictures (scans, screenshots, photos of pages) are read through OCR.</summary>
internal static class ImageReader
{
    public static DistilledDocument Read(Stream stream, DistillOptions options)
    {
        if (options.Ocr == null)
            throw new DistillException("Image files need an OCR engine. Set DistillOptions.Ocr to read them.");

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var data = buffer.ToArray();
        var mediaType = ImageStore.MediaTypeOf(data) ?? "application/octet-stream";

        var images = new ImageStore(options.ExtractImages);
        var blocks = new List<Block>();
        if (images.Add(data, mediaType, 1) is { } name) blocks.Add(new Image("", name) { Page = 1 });
        blocks.AddRange(Ocr.Paragraphs(options.Ocr.Recognize(data, mediaType), 1));
        return new DistilledDocument(SourceFormat.Image, blocks, 1, images.Images);
    }
}

internal static class Ocr
{
    /// <summary>OCR output keeps line breaks of the scan; blank lines mark paragraphs.</summary>
    public static IEnumerable<Block> Paragraphs(string? text, int page) =>
        (text ?? "").Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Inline.Normalize(p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).DefaultIfEmpty("").Aggregate(PdfReader.JoinText)))
            .Where(p => p.Length > 0)
            .Select(p => new Paragraph(p) { Page = page });
}
