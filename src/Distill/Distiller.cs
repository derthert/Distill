using Distill.Readers;

namespace Distill;

public enum SourceFormat
{
    Pdf,
    Docx,
    Xlsx,
    Pptx,
    Html,
    Csv,
    Text,
    Markdown,
    Epub,
    Odt,
    Rtf,
    Image,
}

public sealed record DistillOptions
{
    /// <summary>Drops running headers, footers and page numbers that repeat across PDF pages.</summary>
    public bool RemoveHeadersAndFooters { get; init; } = true;

    /// <summary>Includes speaker notes when reading presentations.</summary>
    public bool IncludeSlideNotes { get; init; } = true;

    /// <summary>For HTML, keeps only the main content and drops navigation, headers and footers.</summary>
    public bool HtmlMainContentOnly { get; init; } = true;

    /// <summary>Collects pictures from PDF, Word and PowerPoint files into <see cref="DistilledDocument.Images"/> and links them from the Markdown.</summary>
    public bool ExtractImages { get; init; }

    /// <summary>Reads text from scanned PDF pages and image files. Distill ships no OCR engine; plug in the one you use.</summary>
    public IOcrEngine? Ocr { get; init; }

    public static DistillOptions Default { get; } = new();
}

/// <summary>Turns an image into text. Implement it over Tesseract, Azure AI Vision, a vision LLM or any other engine.</summary>
public interface IOcrEngine
{
    /// <param name="image">Encoded image bytes, such as a PNG or JPEG file.</param>
    /// <param name="mediaType">The image type, such as "image/png".</param>
    /// <returns>The recognized text. Blank lines separate paragraphs.</returns>
    string Recognize(byte[] image, string mediaType);
}

public static class OcrEngine
{
    /// <summary>Wraps a function as an <see cref="IOcrEngine"/>.</summary>
    public static IOcrEngine From(Func<byte[], string, string> recognize) => new FuncEngine(recognize);

    private sealed class FuncEngine(Func<byte[], string, string> recognize) : IOcrEngine
    {
        public string Recognize(byte[] image, string mediaType) => recognize(image, mediaType);
    }
}

public sealed class DistillException : Exception
{
    public DistillException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Turns documents into clean, structured Markdown for LLMs and search.</summary>
public static class Distiller
{
    public static DistilledDocument FromFile(string path, DistillOptions? options = null)
    {
        using var stream = File.OpenRead(path);
        return FromStream(stream, Path.GetFileName(path), options);
    }

    /// <param name="stream">The document. It does not need to be seekable.</param>
    /// <param name="fileName">Name or extension used to tell the format, such as "report.pdf" or ".pdf". Content is sniffed when it is missing.</param>
    /// <param name="options">Reading options, or null for the defaults.</param>
    public static DistilledDocument FromStream(Stream stream, string? fileName = null, DistillOptions? options = null)
    {
        var seekable = EnsureSeekable(stream);
        var format = FormatDetector.Detect(seekable, fileName)
            ?? throw new DistillException($"Could not tell the format of '{fileName ?? "stream"}'. Supported: PDF, DOCX, XLSX, PPTX, ODT, RTF, EPUB, HTML, CSV, TXT, MD and images (with OCR).");
        return FromStream(seekable, format, options);
    }

    public static DistilledDocument FromStream(Stream stream, SourceFormat format, DistillOptions? options = null)
    {
        options ??= DistillOptions.Default;
        var seekable = EnsureSeekable(stream);
        try
        {
            return format switch
            {
                SourceFormat.Pdf => PdfReader.Read(seekable, options),
                SourceFormat.Docx => DocxReader.Read(seekable, options),
                SourceFormat.Xlsx => XlsxReader.Read(seekable),
                SourceFormat.Pptx => PptxReader.Read(seekable, options),
                SourceFormat.Html => HtmlReader.Read(seekable, options),
                SourceFormat.Csv => CsvReader.Read(seekable),
                SourceFormat.Markdown => TextReaders.ReadMarkdown(seekable),
                SourceFormat.Epub => EpubReader.Read(seekable, options),
                SourceFormat.Odt => OdtReader.Read(seekable),
                SourceFormat.Rtf => RtfReader.Read(seekable),
                SourceFormat.Image => ImageReader.Read(seekable, options),
                _ => TextReaders.ReadText(seekable),
            };
        }
        catch (Exception e) when (e is not DistillException)
        {
            throw new DistillException($"Could not read the {format} document: {e.Message}", e);
        }
    }

    public static DistilledDocument FromBytes(byte[] data, string? fileName = null, DistillOptions? options = null) =>
        FromStream(new MemoryStream(data, writable: false), fileName, options);

    public static DistilledDocument FromHtml(string html, DistillOptions? options = null) =>
        HtmlReader.Read(html, options ?? DistillOptions.Default);

    private static Stream EnsureSeekable(Stream stream)
    {
        if (stream.CanSeek) return stream;
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        return copy;
    }
}
