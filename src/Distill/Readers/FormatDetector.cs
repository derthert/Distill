using System.IO.Compression;
using System.Text;

namespace Distill.Readers;

internal static class FormatDetector
{
    private static readonly Dictionary<string, SourceFormat> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = SourceFormat.Pdf,
        [".docx"] = SourceFormat.Docx,
        [".docm"] = SourceFormat.Docx,
        [".xlsx"] = SourceFormat.Xlsx,
        [".xlsm"] = SourceFormat.Xlsx,
        [".pptx"] = SourceFormat.Pptx,
        [".pptm"] = SourceFormat.Pptx,
        [".html"] = SourceFormat.Html,
        [".htm"] = SourceFormat.Html,
        [".xhtml"] = SourceFormat.Html,
        [".csv"] = SourceFormat.Csv,
        [".tsv"] = SourceFormat.Csv,
        [".md"] = SourceFormat.Markdown,
        [".markdown"] = SourceFormat.Markdown,
        [".txt"] = SourceFormat.Text,
        [".text"] = SourceFormat.Text,
        [".log"] = SourceFormat.Text,
        [".epub"] = SourceFormat.Epub,
        [".odt"] = SourceFormat.Odt,
        [".rtf"] = SourceFormat.Rtf,
        [".png"] = SourceFormat.Image,
        [".jpg"] = SourceFormat.Image,
        [".jpeg"] = SourceFormat.Image,
        [".gif"] = SourceFormat.Image,
        [".bmp"] = SourceFormat.Image,
        [".tif"] = SourceFormat.Image,
        [".tiff"] = SourceFormat.Image,
        [".webp"] = SourceFormat.Image,
    };

    public static SourceFormat? Detect(Stream stream, string? fileName)
    {
        if (fileName != null)
        {
            var ext = fileName.StartsWith('.') ? fileName : Path.GetExtension(fileName);
            if (Extensions.TryGetValue(ext, out var known)) return known;
        }
        return Sniff(stream);
    }

    private static SourceFormat? Sniff(Stream stream)
    {
        long start = stream.Position;
        try
        {
            var head = new byte[512];
            int read = stream.Read(head, 0, head.Length);
            if (read == 0) return SourceFormat.Text;

            if (read >= 4 && head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F') return SourceFormat.Pdf;
            if (read >= 2 && head[0] == 'P' && head[1] == 'K') { stream.Position = start; return SniffOfficeZip(stream); }
            if (ImageStore.MediaTypeOf(head[..read]) != null) return SourceFormat.Image;

            var text = Encoding.UTF8.GetString(head, 0, read).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
            if (text.StartsWith("{\\rtf", StringComparison.Ordinal)) return SourceFormat.Rtf;
            if (text.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || text.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                return SourceFormat.Html;
            if (Array.IndexOf(head, (byte)0, 0, read) >= 0) return null;
            return SourceFormat.Text;
        }
        finally
        {
            stream.Position = start;
        }
    }

    private static SourceFormat? SniffOfficeZip(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        // EPUB and OpenDocument name their type in a "mimetype" entry
        if (zip.GetEntry("mimetype") is { } mimetype)
        {
            using var reader = new StreamReader(mimetype.Open());
            var type = reader.ReadToEnd().Trim();
            if (type == "application/epub+zip") return SourceFormat.Epub;
            if (type == "application/vnd.oasis.opendocument.text") return SourceFormat.Odt;
        }

        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.StartsWith("word/", StringComparison.Ordinal)) return SourceFormat.Docx;
            if (entry.FullName.StartsWith("xl/", StringComparison.Ordinal)) return SourceFormat.Xlsx;
            if (entry.FullName.StartsWith("ppt/", StringComparison.Ordinal)) return SourceFormat.Pptx;
        }
        return null;
    }
}
