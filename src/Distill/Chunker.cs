using System.Text.RegularExpressions;

namespace Distill;

public sealed class ChunkOptions
{
    /// <summary>Upper bound for a chunk's size, as measured by <see cref="TokenCounter"/>.</summary>
    public int MaxTokens { get; init; } = 512;

    /// <summary>Starts each chunk's text with the headings it sits under.</summary>
    public bool IncludeHeadings { get; init; } = true;

    public Func<string, int> TokenCounter { get; init; } = EstimateTokens;

    /// <summary>A rough count (about four characters per token) that needs no tokenizer.</summary>
    public static int EstimateTokens(string text) => (text.Length + 3) / 4;
}

/// <summary>A retrieval-sized piece of a document.</summary>
public sealed record Chunk(
    int Index,
    string Text,
    string Content,
    IReadOnlyList<string> Headings,
    int? FirstPage,
    int? LastPage,
    int Tokens);

internal static partial class Chunker
{
    public static IReadOnlyList<Chunk> Split(IReadOnlyList<Block> blocks, ChunkOptions options)
    {
        if (options.MaxTokens < 16) throw new ArgumentOutOfRangeException(nameof(options), "MaxTokens must be at least 16.");

        var chunks = new List<Chunk>();
        var headings = new List<Heading>();
        var current = new List<Block>();

        void Flush()
        {
            if (current.Count == 0) return;
            var content = MarkdownWriter.Write(current).TrimEnd();
            var path = headings.Select(h => h.Text).ToList();
            var text = options.IncludeHeadings && path.Count > 0
                ? string.Join("\n", headings.Select(h => new string('#', h.Level) + " " + h.Text)) + "\n\n" + content
                : content;
            var pages = current.Select(b => b.Page).Where(p => p != null).ToList();
            chunks.Add(new Chunk(chunks.Count, text, content, path, pages.Min(), pages.Max(), options.TokenCounter(text)));
            current.Clear();
        }

        int Size(IEnumerable<Block> items) => options.TokenCounter(MarkdownWriter.Write(items));

        foreach (var block in blocks)
        {
            if (block is Heading heading)
            {
                Flush();
                headings.RemoveAll(h => h.Level >= heading.Level);
                headings.Add(heading);
                continue;
            }

            // Leave room for the heading lines that are prepended to every chunk
            int budget = options.MaxTokens - (options.IncludeHeadings ? Size(headings) : 0);
            budget = Math.Max(budget, options.MaxTokens / 2);

            foreach (var piece in Fit(block, budget, options))
            {
                if (current.Count > 0 && Size(current.Append(piece)) > budget) Flush();
                current.Add(piece);
            }
        }

        Flush();
        return chunks;
    }

    /// <summary>Breaks a block that is too large on its own: tables by rows, text by sentences.</summary>
    private static IEnumerable<Block> Fit(Block block, int budget, ChunkOptions options)
    {
        if (options.TokenCounter(MarkdownWriter.Write(block)) <= budget)
        {
            yield return block;
            yield break;
        }

        if (block is Table table && table.Rows.Count > 2)
        {
            // Every part repeats the header row so it can be read on its own
            var header = table.Rows[0];
            var rows = new List<IReadOnlyList<string>> { header };
            foreach (var row in table.Rows.Skip(1))
            {
                rows.Add(row);
                if (rows.Count > 2 && options.TokenCounter(MarkdownWriter.Write(new Table(rows))) > budget)
                {
                    rows.RemoveAt(rows.Count - 1);
                    yield return table with { Rows = rows.ToList() };
                    rows = new List<IReadOnlyList<string>> { header, row };
                }
            }
            yield return table with { Rows = rows };
            yield break;
        }

        if (block is Paragraph paragraph)
        {
            var part = "";
            foreach (var sentence in Sentence().Split(paragraph.Text))
            {
                var next = part.Length == 0 ? sentence : part + " " + sentence;
                if (part.Length > 0 && options.TokenCounter(next) > budget)
                {
                    yield return paragraph with { Text = part };
                    next = sentence;
                }
                part = next;
            }
            if (part.Length > 0) yield return paragraph with { Text = part };
            yield break;
        }

        yield return block;
    }

    [GeneratedRegex(@"(?<=[.!?])\s+(?=\S)")]
    private static partial Regex Sentence();
}
