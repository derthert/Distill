namespace Distill.Tests;

public class MarkdownAndChunkTests
{
    [Fact]
    public void Writer_numbers_ordered_lists_per_level_and_escapes_cells()
    {
        var md = MarkdownWriter.Write(new Block[]
        {
            new ListItem("one", 0, true),
            new ListItem("nested", 1, true),
            new ListItem("two", 0, true),
            new Table(new[] { new[] { "a|b", "c" }, new[] { "1" } }),
            new Paragraph("# not a heading"),
        });

        Assert.Contains("1. one\n  1. nested\n2. two", md);
        Assert.Contains("| a\\|b | c |\n| --- | --- |\n| 1 |  |", md);
        Assert.Contains("\\# not a heading", md);
    }

    [Fact]
    public void Chunks_follow_headings_and_carry_their_path()
    {
        var doc = new DistilledDocument(SourceFormat.Markdown, new Block[]
        {
            new Heading(1, "Guide"),
            new Paragraph("Intro."),
            new Heading(2, "Install"),
            new Paragraph("Run setup."),
            new Heading(2, "Use"),
            new Paragraph("Call it."),
        });

        var chunks = doc.Chunk(maxTokens: 64);

        Assert.Equal(3, chunks.Count);
        Assert.Equal(new[] { "Guide", "Install" }, chunks[1].Headings);
        Assert.Equal("# Guide\n## Install\n\nRun setup.", chunks[1].Text);
        Assert.Equal("Run setup.", chunks[1].Content);
    }

    [Fact]
    public void Large_tables_are_split_by_rows_and_repeat_the_header()
    {
        var rows = new List<IReadOnlyList<string>> { new[] { "Id", "Name" } };
        rows.AddRange(Enumerable.Range(1, 200).Select(i => new[] { i.ToString(), "Item number " + i }));
        var doc = new DistilledDocument(SourceFormat.Csv, new Block[] { new Table(rows) });

        var chunks = doc.Chunk(maxTokens: 100);

        Assert.True(chunks.Count > 5);
        Assert.All(chunks, c => Assert.StartsWith("| Id | Name |", c.Text));
        Assert.All(chunks, c => Assert.True(c.Tokens <= 100, $"chunk {c.Index} has {c.Tokens} tokens"));
        Assert.Contains("| 200 | Item number 200 |", chunks[^1].Text);
    }

    [Fact]
    public void Long_paragraphs_are_split_at_sentences()
    {
        var text = string.Join(" ", Enumerable.Range(1, 60).Select(i => $"Sentence number {i} is here."));
        var doc = new DistilledDocument(SourceFormat.Text, new Block[] { new Paragraph(text) });

        var chunks = doc.Chunk(maxTokens: 50);

        Assert.True(chunks.Count > 3);
        Assert.All(chunks, c => Assert.EndsWith(".", c.Content));
        Assert.Equal(text, string.Join(" ", chunks.Select(c => c.Content)));
    }

    [Fact]
    public void Chunks_report_their_page_range()
    {
        var doc = new DistilledDocument(SourceFormat.Pdf, new Block[]
        {
            new Paragraph("First.") { Page = 2 },
            new Paragraph("Second.") { Page = 3 },
        });

        var chunk = Assert.Single(doc.Chunk());
        Assert.Equal(2, chunk.FirstPage);
        Assert.Equal(3, chunk.LastPage);
    }

    [Fact]
    public void A_custom_tokenizer_can_be_used()
    {
        var doc = new DistilledDocument(SourceFormat.Text, new Block[] { new Paragraph("a b c d e f g h") });
        var chunk = Assert.Single(doc.Chunk(maxTokens: 64, tokenCounter: t => t.Split(' ').Length));
        Assert.Equal(8, chunk.Tokens);
    }
}
