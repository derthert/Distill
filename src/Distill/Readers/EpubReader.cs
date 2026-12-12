using System.IO.Compression;
using System.Xml.Linq;

namespace Distill.Readers;

/// <summary>EPUB is a zip of XHTML chapters; the package file lists them in reading order.</summary>
internal static class EpubReader
{
    public static DistilledDocument Read(Stream stream, DistillOptions options)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var container = Load(zip, "META-INF/container.xml") ?? throw new DistillException("The EPUB has no META-INF/container.xml.");
        var packagePath = container.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value
            ?? throw new DistillException("The EPUB container names no package file.");
        var package = Load(zip, packagePath) ?? throw new DistillException($"The EPUB package '{packagePath}' is missing.");
        var root = packagePath.Contains('/') ? packagePath[..(packagePath.LastIndexOf('/') + 1)] : "";

        var manifest = package.Descendants().Where(e => e.Name.LocalName == "item")
            .Where(e => e.Attribute("id") != null)
            .GroupBy(e => e.Attribute("id")!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        // Chapters often put their title in <header>, so keep the whole body
        var chapterOptions = options with { HtmlMainContentOnly = false };
        var blocks = new List<Block>();
        int chapter = 0;

        foreach (var itemref in package.Descendants().Where(e => e.Name.LocalName == "itemref"))
        {
            if (itemref.Attribute("idref")?.Value is not { } id || !manifest.TryGetValue(id, out var item)) continue;
            if ((item.Attribute("properties")?.Value ?? "").Split(' ').Contains("nav")) continue;
            if (item.Attribute("href")?.Value is not { } href || zip.GetEntry(root + Uri.UnescapeDataString(href)) is not { } entry) continue;

            chapter++;
            using var html = entry.Open();
            var doc = HtmlReader.Read(html, chapterOptions);
            int page = chapter;
            blocks.AddRange(doc.Blocks.Select(b => b with { Page = page }));
        }
        return new DistilledDocument(SourceFormat.Epub, blocks, chapter);
    }

    private static XDocument? Load(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
