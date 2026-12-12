namespace Distill;

/// <summary>The result of distilling a file: structured blocks, Markdown and chunks.</summary>
public sealed class DistilledDocument
{
    private string? _markdown;

    public DistilledDocument(SourceFormat format, IReadOnlyList<Block> blocks, int? pageCount = null)
    {
        Format = format;
        Blocks = blocks;
        PageCount = pageCount;
    }

    public SourceFormat Format { get; }

    public IReadOnlyList<Block> Blocks { get; }

    /// <summary>Number of pages, slides or sheets, when the format has them.</summary>
    public int? PageCount { get; }

    /// <summary>The first top-level heading, if any.</summary>
    public string? Title => Blocks.OfType<Heading>().OrderBy(h => h.Level).FirstOrDefault()?.Text;

    public string Markdown => _markdown ??= MarkdownWriter.Write(Blocks);

    /// <summary>Splits the document into heading-aware chunks for embedding and retrieval.</summary>
    public IReadOnlyList<Chunk> Chunk(int maxTokens = 512, Func<string, int>? tokenCounter = null) =>
        Chunker.Split(Blocks, new ChunkOptions { MaxTokens = maxTokens, TokenCounter = tokenCounter ?? ChunkOptions.EstimateTokens });

    public IReadOnlyList<Chunk> Chunk(ChunkOptions options) => Chunker.Split(Blocks, options);

    public override string ToString() => Markdown;
}
