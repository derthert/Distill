using System.Text;

namespace Distill.Tests;

public class FeatureTests
{
    private static readonly DistillOptions WithImages = new() { ExtractImages = true };

    [Fact]
    public void Pdf_ruled_tables_keep_wrapped_cells_in_one_row()
    {
        var md = Distiller.FromBytes(MoreSamples.RuledTablePdf(), "notes.pdf").Markdown;

        Assert.Contains("| Item | Notes |\n| --- | --- |\n| Widget | Ships in two boxes and needs assembly |", md);
        Assert.Contains("Questions go to the warehouse team.", md);
        Assert.True(md.IndexOf("Shipping notes") < md.IndexOf("| Item"), "table should follow the text above it");
    }

    [Fact]
    public void Pdf_pictures_are_extracted_in_place()
    {
        var doc = Distiller.FromBytes(MoreSamples.PdfWithPicture(), "chart.pdf", WithImages);

        var image = Assert.Single(doc.Images);
        Assert.Equal("image/png", image.MediaType);
        Assert.Equal(1, image.Page);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, image.Data[..4]);

        var md = doc.Markdown;
        Assert.Contains("![](image-1.png)", md);
        Assert.True(md.IndexOf("Quarterly chart") < md.IndexOf("![]") && md.IndexOf("![]") < md.IndexOf("Revenue rose"), md);
    }

    [Fact]
    public void Pictures_are_left_out_unless_asked_for()
    {
        var doc = Distiller.FromBytes(MoreSamples.PdfWithPicture(), "chart.pdf");
        Assert.Empty(doc.Images);
        Assert.DoesNotContain("![", doc.Markdown);
    }

    [Fact]
    public void Scanned_pdf_pages_go_through_ocr()
    {
        string? seenType = null;
        var ocr = OcrEngine.From((image, type) => { seenType = type; return "Invoice 42\nfor services\n\nTotal due: 120 EUR"; });

        var doc = Distiller.FromBytes(MoreSamples.ScannedPdf(), "scan.pdf", new DistillOptions { Ocr = ocr });

        Assert.Equal("image/png", seenType);
        Assert.Equal("Invoice 42 for services\n\nTotal due: 120 EUR\n", doc.Markdown);
        Assert.All(doc.Blocks, b => Assert.Equal(1, b.Page));
    }

    [Fact]
    public void Image_files_need_and_use_an_ocr_engine()
    {
        var png = MoreSamples.Png(30, 30);
        Assert.Throws<DistillException>(() => Distiller.FromBytes(png, "photo.png"));

        var doc = Distiller.FromBytes(png, options: new DistillOptions { Ocr = OcrEngine.From((_, _) => "Hello from a photo") });
        Assert.Equal(SourceFormat.Image, doc.Format);
        Assert.Equal("Hello from a photo\n", doc.Markdown);
    }

    [Fact]
    public void Docx_pictures_keep_their_alt_text()
    {
        var doc = Distiller.FromBytes(MoreSamples.DocxWithPicture(), "logo.docx", WithImages);

        Assert.Single(doc.Images);
        Assert.Contains("Our logo: ![Company logo](image-1.png)", doc.Markdown);
    }

    [Fact]
    public void Repeated_pictures_are_stored_once()
    {
        var doc = Distiller.FromBytes(MoreSamples.PptxWithPictures(), "team.pptx", WithImages);

        Assert.Single(doc.Images);
        Assert.Equal(2, doc.Blocks.OfType<Image>().Count());
        Assert.All(doc.Blocks.OfType<Image>(), i => Assert.Equal("Team photo", i.Alt));
    }

    [Fact]
    public void Epub_reads_chapters_in_spine_order()
    {
        var doc = Distiller.FromBytes(MoreSamples.Epub(), "guide.epub");

        Assert.Equal(SourceFormat.Epub, doc.Format);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal("# Birds\n\nLook up at dawn.\n\n# Trees\n\n- Oak\n- Pine\n", doc.Markdown);
        Assert.Equal(2, doc.Blocks.OfType<Heading>().Last().Page);
    }

    [Fact]
    public void Odt_reads_headings_emphasis_links_lists_and_tables()
    {
        var md = Distiller.FromBytes(MoreSamples.Odt(), "plan.odt").Markdown;

        Assert.Contains("# Launch plan", md);
        Assert.Contains("We ship **on Monday**. See [the plan](https://example.com/plan).", md);
        Assert.Contains("1. Freeze code\n2. Tag release", md);
        Assert.Contains("| Owner | Task |\n| --- | --- |\n| Mia | Notes |", md);
    }

    [Fact]
    public void Rtf_reads_headings_encoding_lists_and_tables()
    {
        var md = Distiller.FromBytes(Encoding.Latin1.GetBytes(MoreSamples.Rtf), "notes.rtf").Markdown;

        Assert.Contains("# Project notes", md);
        Assert.Contains("Caf\u00E9 opens at 9 \u20AC daily. **Bold** word.", md);
        Assert.Contains("- First item\n- Second item", md);
        Assert.Contains("| Name | Role |\n| --- | --- |\n| Ada | Engineer |", md);
        Assert.EndsWith("After table.\n", md);
        Assert.DoesNotContain("Arial", md);
    }

    [Theory]
    [InlineData("epub", SourceFormat.Epub)]
    [InlineData("odt", SourceFormat.Odt)]
    [InlineData("rtf", SourceFormat.Rtf)]
    public void New_formats_are_sniffed_without_a_name(string kind, SourceFormat expected)
    {
        var bytes = kind switch { "epub" => MoreSamples.Epub(), "odt" => MoreSamples.Odt(), _ => Encoding.Latin1.GetBytes(MoreSamples.Rtf) };
        Assert.Equal(expected, Distiller.FromBytes(bytes).Format);
    }

    [Fact]
    public void Sections_and_outline_help_navigate_long_documents()
    {
        var doc = Distiller.FromBytes(Samples.Pdf(), "report.pdf");

        Assert.Equal(new[] { "Annual Report 2026", "Revenue by region", "Highlights", "Section 2", "Section 3" }, doc.Outline.Select(h => h.Text));
        var section = doc.Section("revenue");
        Assert.NotNull(section);
        Assert.StartsWith("## Revenue by region", section);
        Assert.Contains("| Europe | 1,200 | 1,350 |", section);
        Assert.DoesNotContain("Highlights", section);
        Assert.Null(doc.Section("nothing like this"));
    }
}
