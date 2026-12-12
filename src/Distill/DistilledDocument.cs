namespace Distill;

/// <summary>The result of distilling a file: structured blocks, Markdown, chunks and images.</summary>
public sealed class DistilledDocument
{
    private string? _markdown;

    public DistilledDocument(SourceFormat format, IReadOnlyList<Block> blocks, int? pageCount = null, IReadOnlyList<DocumentImage>? images = null)
    {
        Format = format;
        Blocks = blocks;
        PageCount = pageCount;
        Images = images ?? Array.Empty<DocumentImage>();
    }

    public SourceFormat Format { get; }

    public IReadOnlyList<Block> Blocks { get; }

    /// <summary>Number of pages, slides, sheets or chapters, when the format has them.</summary>
    public int? PageCount { get; }

    /// <summary>Pictures found in the document. Empty unless <see cref="DistillOptions.ExtractImages"/> is on.</summary>
    public IReadOnlyList<DocumentImage> Images { get; }

    /// <summary>The first top-level heading, if any.</summary>
    public string? Title => Blocks.OfType<Heading>().OrderBy(h => h.Level).FirstOrDefault()?.Text;

    /// <summary>All headings in order, as a table of contents.</summary>
    public IReadOnlyList<Heading> Outline => Blocks.OfType<Heading>().ToList();

    public string Markdown => _markdown ??= MarkdownWriter.Write(Blocks);

    /// <summary>
    /// The Markdown under the first heading that contains <paramref name="heading"/> (case ignored),
    /// up to the next heading of the same or a higher level. Null when no heading matches.
    /// </summary>
    public string? Section(string heading)
    {
        int start = -1;
        for (int i = 0; i < Blocks.Count; i++)
            if (Blocks[i] is Heading h && h.Text.Contains(heading, StringComparison.OrdinalIgnoreCase)) { start = i; break; }
        if (start < 0) return null;

        int level = ((Heading)Blocks[start]).Level;
        var section = Blocks.Skip(start).TakeWhile((b, i) => i == 0 || b is not Heading h || h.Level > level);
        return MarkdownWriter.Write(section);
    }

    /// <summary>Splits the document into heading-aware chunks for embedding and retrieval.</summary>
    public IReadOnlyList<Chunk> Chunk(int maxTokens = 512, Func<string, int>? tokenCounter = null) =>
        Chunker.Split(Blocks, new ChunkOptions { MaxTokens = maxTokens, TokenCounter = tokenCounter ?? ChunkOptions.EstimateTokens });

    public IReadOnlyList<Chunk> Chunk(ChunkOptions options) => Chunker.Split(Blocks, options);

    /// <summary>The Markdown, optionally with &lt;!-- page N --&gt; markers so quotes can cite their page.</summary>
    public string ToMarkdown(bool pageMarkers) => pageMarkers ? MarkdownWriter.Write(Blocks, pageMarkers: true) : Markdown;

    public override string ToString() => Markdown;
}
