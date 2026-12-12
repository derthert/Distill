namespace Distill;

/// <summary>A structural piece of a document. Text is already in inline Markdown.</summary>
public abstract record Block
{
    /// <summary>1-based page the block starts on, when the source has pages.</summary>
    public int? Page { get; init; }
}

public sealed record Heading(int Level, string Text) : Block;

public sealed record Paragraph(string Text) : Block;

public sealed record ListItem(string Text, int Depth = 0, bool Ordered = false) : Block;

/// <summary>A table whose first row is the header.</summary>
public sealed record Table(IReadOnlyList<IReadOnlyList<string>> Rows) : Block
{
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows.Max(r => r.Count);
}

public sealed record CodeBlock(string Text, string? Language = null) : Block;

public sealed record Quote(string Text) : Block;

/// <summary>Markdown taken over as is, for sources that are already Markdown.</summary>
public sealed record RawMarkdown(string Text) : Block;
