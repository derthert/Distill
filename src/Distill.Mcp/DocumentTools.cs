using System.ComponentModel;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Distill.Mcp;

/// <summary>An error the client should see as is.</summary>
internal sealed class ToolError(string message) : McpException(message);

[McpServerToolType]
public static class DocumentTools
{
    private const int DefaultLimit = 60_000;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [McpServerTool(Name = "read_document", ReadOnly = true, Idempotent = true)]
    [Description("Read a local document (PDF, DOCX, XLSX, PPTX, EPUB, ODT, RTF, HTML, CSV, Markdown or text) and return it as clean Markdown with headings, lists and tables. Long documents are cut at maxCharacters; use document_outline and read_section to read them piece by piece.")]
    public static string ReadDocument(
        [Description("Absolute path of the file to read.")] string path,
        [Description("Maximum characters to return. Default 60000.")] int maxCharacters = DefaultLimit,
        [Description("Mark where each page starts with <!-- page N --> comments, for citing page numbers. Default false.")] bool pageMarkers = false)
    {
        var doc = Library.Open(path);
        var markdown = doc.ToMarkdown(pageMarkers);
        var header = Header(doc);
        if (maxCharacters <= 0 || markdown.Length <= maxCharacters) return header + markdown;

        return header + markdown[..maxCharacters] +
            $"\n\n[Truncated: showing {maxCharacters:N0} of {markdown.Length:N0} characters. Call document_outline, then read_section for the parts you need.]";
    }

    [McpServerTool(Name = "document_outline", ReadOnly = true, Idempotent = true)]
    [Description("List the headings of a local document as an indented outline, with page numbers where known. Use it to find the section to read in a long document.")]
    public static string DocumentOutline([Description("Absolute path of the file.")] string path)
    {
        var doc = Library.Open(path);
        var text = new StringBuilder(Header(doc));
        if (doc.Outline.Count == 0) return text.Append("The document has no headings.").ToString();

        int top = doc.Outline.Min(h => h.Level);
        foreach (var heading in doc.Outline)
        {
            text.Append(' ', (heading.Level - top) * 2).Append("- ").Append(heading.Text);
            if (heading.Page is { } page) text.Append(" (p. ").Append(page).Append(')');
            text.Append('\n');
        }
        return text.ToString();
    }

    [McpServerTool(Name = "read_section", ReadOnly = true, Idempotent = true)]
    [Description("Return one section of a local document as Markdown: the first heading that contains the given text (case ignored) and everything under it up to the next heading of the same or higher level.")]
    public static string ReadSection(
        [Description("Absolute path of the file.")] string path,
        [Description("Text to look for in the heading, for example 'Revenue' or '3.2 Installation'.")] string heading)
    {
        var doc = Library.Open(path);
        return doc.Section(heading)
            ?? throw new ToolError($"No heading contains '{heading}'. Headings: {string.Join(" | ", doc.Outline.Select(h => h.Text).Take(40))}");
    }

    [McpServerTool(Name = "chunk_document", ReadOnly = true, Idempotent = true)]
    [Description("Split a local document into heading-aware chunks for embeddings or retrieval. Returns a JSON array; each chunk has text (with its heading path prepended), headings, page range and an estimated token count.")]
    public static string ChunkDocument(
        [Description("Absolute path of the file.")] string path,
        [Description("Maximum tokens per chunk (estimated as characters / 4). Default 512, minimum 16.")] int maxTokens = 512)
    {
        var doc = Library.Open(path);
        if (maxTokens < 16) throw new ToolError("maxTokens must be at least 16.");
        var chunks = doc.Chunk(maxTokens).Select(c => new { c.Index, c.Text, c.Headings, c.FirstPage, c.LastPage, c.Tokens });
        return JsonSerializer.Serialize(chunks, Json);
    }

    private static string Header(DistilledDocument doc)
    {
        var parts = new List<string> { doc.Format.ToString().ToUpperInvariant() };
        if (doc.PageCount is { } pages) parts.Add(doc.Format == SourceFormat.Pptx ? $"{pages} slides" : doc.Format == SourceFormat.Epub ? $"{pages} chapters" : $"{pages} pages");
        if (doc.Title is { } title) parts.Add($"title: {title}");
        return $"<!-- {string.Join(", ", parts)} -->\n\n";
    }
}
