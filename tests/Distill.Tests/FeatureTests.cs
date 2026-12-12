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
    public void Pdf_laws_keep_labels_clauses_and_footnotes()
    {
        var doc = Distiller.FromBytes(MoreSamples.LawPdf(), "act.pdf");
        var md = doc.Markdown;

        Assert.StartsWith("# CUSTOMS ACT[^1]\n\n# FIRST PART General Provisions\n\n## Article 1\n\nArticle 1 - This Act sets", md);
        Assert.Contains("a) \"Office\" means any unit of the customs administration that carries out the formalities laid down in the customs rules;[^2]\n\n" +
            "b) \"Person\" means a natural or legal person and any association of persons that may perform legal acts although it lacks the status of a legal person;", md);
        Assert.Contains("[^1]: Consolidated text as amended on 2/6/2026.", md);
        Assert.Contains("[^2]: Amended by Act 5911 of 18/6/2009, which replaced the word \"department\" with \"office\".", md);
        Assert.Contains("## Article 3\n\nArticle 3 - (Repealed: 18/6/2009-5911/68)", md);
        Assert.DoesNotContain("\n2\n", md);

        Assert.StartsWith("Article 2 - In this Act;", doc.Section("Article 2")!.Split("\n\n")[1]);
        Assert.Contains("<!-- page 2 -->\n\n## Article 3", doc.ToMarkdown(pageMarkers: true));
    }

    [Fact]
    public void Pdf_record_tables_keep_wrapped_descriptions_in_their_cells()
    {
        var doc = Distiller.FromBytes(MoreSamples.RecordTablePdf(), "decisions.pdf");
        var table = Assert.Single(doc.Blocks.OfType<Table>());

        Assert.Equal(7, table.Rows.Count);
        Assert.Equal(new[] { "No Product description", "Code", "Rationale" }, table.Rows[0]);
        Assert.Equal(new[] { "1. Product called Banana Cream in the form of banana-shaped foam pieces covered with a cocoa coating. It is put up for retail sale in 255 g packs.", "1806.90", "GIRs 1 and 6" }, table.Rows[1]);
        Assert.Equal(new[] { "3. Classification of the 253 products of the INN List 132", "", "GIRs 1" }, table.Rows[3]);
        Assert.Equal("4. Horizontal freezer with sliding doors that can operate in three modes: 1. Freezer 2. Cooler", table.Rows[4][0]);
        Assert.Equal(new[] { "5. Display panel consisting of a liquid crystal module and a driver board", "8524.99", "GIRs 1 and 6" }, table.Rows[5]);
        Assert.Equal(new[] { "6. Aluminium rondel, stamped and annealed", "7606.91", "GIRs 1 and 6" }, table.Rows[6]);
        Assert.Contains("Requests should be sent to the secretariat", doc.Markdown);
        Assert.DoesNotContain("| Requests", doc.Markdown);
    }

    [Fact]
    public void Pdf_divisions_nest_and_endnotes_become_footnotes()
    {
        var md = Distiller.FromBytes(MoreSamples.RegulationPdf(), "regulation.pdf").Markdown;

        Assert.StartsWith("# CUSTOMS REGULATION\n\n## PART I General Provisions\n\n### CHAPTER I Aim and Scope\n\n#### ARTICLE 1", md);
        Assert.Contains("### CHAPTER II Definitions", md);
        Assert.Contains("## PART II Final Provisions", md);
        Assert.Contains("goods and persons. (Amended:OG-1/2/2024)[^1]", md);
        Assert.Contains("[^1]: This change enters into force on the first day of the next year.", md);
        Assert.Contains("on the date of publication.[^2]", md);
        Assert.Contains("[^2]: This change enters into force thirty days after its publication in the Official Gazette.", md);
        Assert.DoesNotContain("\n(1)\n", md);
        Assert.DoesNotContain("\uE000", md);
        Assert.DoesNotContain("\uE001", md);
    }

    [Fact]
    public void Pdf_page_markers_split_tables_that_run_over_pages()
    {
        var doc = Distiller.FromBytes(MoreSamples.RecordTablePdf(), "decisions.pdf");
        var md = doc.ToMarkdown(pageMarkers: true);

        Assert.Single(doc.Blocks.OfType<Table>());
        Assert.Contains("| 4. Horizontal freezer", md);
        Assert.Contains("<!-- page 2 -->\n\n| No Product description | Code | Rationale |\n| --- | --- | --- |\n| 5. Display panel", md);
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
