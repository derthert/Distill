namespace Distill;

/// <summary>A structural piece of a document. Text is already in inline Markdown.</summary>
public abstract record Block
{
    /// <summary>1-based page the block starts on, when the source has pages.</summary>
    public int? Page { get; init; }
}

public sealed record Heading(int Level, string Text) : Block;

public sealed record Paragraph(string Text) : Block;

/// <summary>A list item. Marker keeps the source's own label, such as "a)" or "(3)", when it carries meaning.</summary>
public sealed record ListItem(string Text, int Depth = 0, bool Ordered = false, string? Marker = null) : Block;

/// <summary>A table whose first row is the header.</summary>
public sealed record Table(IReadOnlyList<IReadOnlyList<string>> Rows) : Block
{
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows.Max(r => r.Count);

    /// <summary>The page each row is on, when the table runs over several pages; null when it is not known.</summary>
    public IReadOnlyList<int>? RowPages { get; init; }
}

public sealed record CodeBlock(string Text, string? Language = null) : Block;

public sealed record Quote(string Text) : Block;

/// <summary>Markdown taken over as is, for sources that are already Markdown.</summary>
public sealed record RawMarkdown(string Text) : Block;

/// <summary>A footnote, referenced from the text as [^Label].</summary>
public sealed record Footnote(string Label, string Text) : Block;

/// <summary>A picture. Source is the name of an image in <see cref="DistilledDocument.Images"/>, or a URL.</summary>
public sealed record Image(string Alt, string? Source = null) : Block;

/// <summary>Image bytes pulled out of a document when <see cref="DistillOptions.ExtractImages"/> is on.</summary>
public sealed record DocumentImage(string Name, string MediaType, byte[] Data, int? Page);
