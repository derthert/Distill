using System.Text;

namespace Distill.Tests;

public class ReaderTests
{
    [Fact]
    public void Docx_keeps_headings_emphasis_lists_links_and_tables()
    {
        var doc = Distiller.FromBytes(Samples.Docx(), "review.docx");

        Assert.Equal(SourceFormat.Docx, doc.Format);
        Assert.Equal("Quarterly review", doc.Title);
        Assert.Contains("# Quarterly review", doc.Markdown);
        Assert.Contains("## Next steps", doc.Markdown);
        Assert.Contains("Revenue grew **strongly** this quarter.", doc.Markdown);
        Assert.Contains("- Hire two engineers", doc.Markdown);
        Assert.Contains("1. Close the audit\n2. Publish the report", doc.Markdown);
        Assert.Contains("> Numbers are unaudited.", doc.Markdown);
        Assert.Contains("[terms](https://example.com/terms)", doc.Markdown);
        Assert.Contains("| Region | Revenue |\n| --- | --- |\n| Europe | 1,200 |", doc.Markdown);
    }

    [Fact]
    public void Xlsx_reads_visible_sheets_with_typed_values()
    {
        var doc = Distiller.FromBytes(Samples.Xlsx(), "orders.xlsx");
        var shipped = DateTime.FromOADate(46000).ToString("yyyy-MM-dd");

        Assert.Equal(1, doc.PageCount);
        Assert.Contains("## Orders", doc.Markdown);
        Assert.Contains($"| Widget | 0.3 | {shipped} |", doc.Markdown);
        Assert.DoesNotContain("secret", doc.Markdown);
    }

    [Fact]
    public void Pptx_reads_titles_bullets_text_and_notes()
    {
        var doc = Distiller.FromBytes(Samples.Pptx(), "deck.pptx");

        Assert.Contains("## Roadmap", doc.Markdown);
        Assert.Contains("- Ship version one\n- Collect feedback", doc.Markdown);
        Assert.Contains("Questions welcome", doc.Markdown);
        Assert.Contains("> **Notes:** Mention the launch date", doc.Markdown);
        Assert.All(doc.Blocks, b => Assert.Equal(1, b.Page));
    }

    [Fact]
    public void Pptx_notes_can_be_left_out()
    {
        var doc = Distiller.FromBytes(Samples.Pptx(), "deck.pptx", new DistillOptions { IncludeSlideNotes = false });
        Assert.DoesNotContain("launch date", doc.Markdown);
    }

    [Fact]
    public void Pdf_recovers_structure_from_layout()
    {
        var doc = Distiller.FromBytes(Samples.Pdf(), "report.pdf");
        var md = doc.Markdown;

        Assert.Equal(3, doc.PageCount);
        Assert.Contains("# Annual Report 2026", md);
        Assert.Contains("## Revenue by region", md);
        Assert.Contains("grew revenue across every region", md);
        Assert.Contains("| Region | Q1 | Q2 |", md);
        Assert.Contains("| Americas | 1,540 | 1,610 |", md);
        Assert.Contains("- Opened offices in Lisbon and Seoul\n- Launched the partner program", md);
        Assert.Contains("## Section 3", md);
        Assert.DoesNotContain("ACME Corporation", md);
        Assert.DoesNotContain("of 3", md);
    }

    [Fact]
    public void Pdf_header_removal_can_be_turned_off()
    {
        var doc = Distiller.FromBytes(Samples.Pdf(), "report.pdf", new DistillOptions { RemoveHeadersAndFooters = false });
        Assert.Contains("ACME Corporation", doc.Markdown);
    }

    [Fact]
    public void Pdf_blocks_carry_page_numbers()
    {
        var doc = Distiller.FromBytes(Samples.Pdf(), "report.pdf");
        Assert.Equal(1, doc.Blocks.OfType<Table>().Single().Page);
        Assert.Equal(3, doc.Blocks.OfType<Heading>().Last().Page);
    }

    [Fact]
    public void Html_keeps_main_content_and_drops_page_chrome()
    {
        const string html = """
            <html><head><title>t</title><script>track()</script></head><body>
              <nav><a href="/">Home</a></nav>
              <main>
                <h1>Install<a class="headerlink" href="#install">¶</a></h1>
                <p>Run the <code>setup</code> command, then read the <a href="https://example.com/docs">docs</a>.</p>
                <ul><li>Fast<ul><li>Really fast</li></ul></li><li>Small</li></ul>
                <pre><code class="language-bash">dotnet add package Distill</code></pre>
                <table><tr><th>OS</th><th>Supported</th></tr><tr><td>Linux</td><td>Yes</td></tr></table>
              </main>
              <footer>Copyright</footer>
            </body></html>
            """;
        var md = Distiller.FromHtml(html).Markdown;

        Assert.StartsWith("# Install", md);
        Assert.Contains("Run the `setup` command, then read the [docs](https://example.com/docs).", md);
        Assert.Contains("- Fast\n  - Really fast\n- Small", md);
        Assert.Contains("```bash\ndotnet add package Distill\n```", md);
        Assert.Contains("| OS | Supported |\n| --- | --- |\n| Linux | Yes |", md);
        Assert.DoesNotContain("Home", md);
        Assert.DoesNotContain("Copyright", md);
        Assert.DoesNotContain("track", md);
    }

    [Fact]
    public void Csv_handles_quotes_and_other_delimiters()
    {
        var csv = "name;note\n\"Smith, J\";\"said \"\"hi\"\"\"\nLee;\"two\nlines\"\n";
        var md = Distiller.FromBytes(Encoding.UTF8.GetBytes(csv), "people.csv").Markdown;

        Assert.Contains("| Smith, J | said \"hi\" |", md);
        Assert.Contains("| Lee | two lines |", md);
    }

    [Fact]
    public void Markdown_input_is_kept_and_headings_are_lifted()
    {
        var md = "# Guide\n\nIntro text.\n\n```\n# not a heading\n```\n\n## Usage\n\nCall it.\n";
        var doc = Distiller.FromBytes(Encoding.UTF8.GetBytes(md), "guide.md");

        Assert.Equal(new[] { "Guide", "Usage" }, doc.Blocks.OfType<Heading>().Select(h => h.Text));
        Assert.Contains("# not a heading", doc.Markdown);
    }

    [Theory]
    [InlineData("docx", SourceFormat.Docx)]
    [InlineData("xlsx", SourceFormat.Xlsx)]
    [InlineData("pptx", SourceFormat.Pptx)]
    [InlineData("pdf", SourceFormat.Pdf)]
    public void Format_is_sniffed_when_the_name_is_missing(string kind, SourceFormat expected)
    {
        var bytes = kind switch { "docx" => Samples.Docx(), "xlsx" => Samples.Xlsx(), "pptx" => Samples.Pptx(), _ => Samples.Pdf() };
        Assert.Equal(expected, Distiller.FromBytes(bytes).Format);
    }

    [Fact]
    public void Non_seekable_streams_are_supported()
    {
        using var stream = new ForwardOnlyStream(Samples.Docx());
        Assert.Contains("Quarterly review", Distiller.FromStream(stream, "a.docx").Markdown);
    }

    [Fact]
    public void Broken_files_raise_a_clear_error()
    {
        var error = Assert.Throws<DistillException>(() => Distiller.FromBytes(new byte[] { 0x50, 0x4B, 1, 2, 3 }, "broken.docx"));
        Assert.Contains("Docx", error.Message);
    }

    private sealed class ForwardOnlyStream : MemoryStream
    {
        public ForwardOnlyStream(byte[] data) : base(data) { }
        public override bool CanSeek => false;
    }
}
