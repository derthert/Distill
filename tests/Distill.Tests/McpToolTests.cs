using Distill.Mcp;

namespace Distill.Tests;

public class McpToolTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("distill-mcp-").FullName;
    private readonly string _report;

    public McpToolTests()
    {
        _report = Path.Combine(_folder, "report.pdf");
        File.WriteAllBytes(_report, Samples.Pdf());
        Library.Roots = new[] { _folder };
    }

    public void Dispose()
    {
        Library.Roots = Array.Empty<string>();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Outline_lists_headings_with_pages()
    {
        var outline = DocumentTools.DocumentOutline(_report);
        Assert.StartsWith("<!-- PDF, 3 pages", outline);
        Assert.Contains("- Annual Report 2026 (p. 1)", outline);
        Assert.Contains("  - Revenue by region (p. 1)", outline);
    }

    [Fact]
    public void Long_documents_are_cut_with_a_hint()
    {
        var text = DocumentTools.ReadDocument(_report, maxCharacters: 100);
        Assert.Contains("[Truncated: showing 100 of", text);
        Assert.Contains("read_section", text);
    }

    [Fact]
    public void Sections_and_chunks_come_back()
    {
        Assert.StartsWith("## Revenue by region", DocumentTools.ReadSection(_report, "REVENUE"));
        Assert.StartsWith("[{\"index\":0,", DocumentTools.ChunkDocument(_report, 64));
    }

    [Fact]
    public void Files_outside_the_roots_are_refused()
    {
        var outside = Path.Combine(Path.GetTempPath(), "distill-outside.txt");
        var error = Assert.ThrowsAny<Exception>(() => DocumentTools.ReadDocument(outside));
        Assert.Contains("outside the folders", error.Message);
        Assert.Contains("is outside", Assert.ThrowsAny<Exception>(() => DocumentTools.ReadDocument(Path.Combine(_folder, "..", "x.txt"))).Message);
    }
}
