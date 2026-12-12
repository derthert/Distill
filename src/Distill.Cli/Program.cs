using System.Text.Encodings.Web;
using System.Text.Json;
using Distill;

const string Usage = """
    distill - turn documents into clean Markdown for LLMs

    Usage:
      distill <file> [options]
      distill <folder> -o <folder> [options]

    Options:
      -o, --out <path>     Write to a file or folder instead of the console
      --chunks [tokens]    Output retrieval chunks as JSON Lines (default 512 tokens)
      --keep-headers       Keep running headers and footers in PDFs
      --no-notes           Leave out slide notes
      -h, --help           Show this help
    """;

string? input = null, output = null;
int? chunkSize = null;
bool keepHeaders = false, noNotes = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-h" or "--help":
            Console.WriteLine(Usage);
            return 0;
        case "-o" or "--out" when i + 1 < args.Length:
            output = args[++i];
            break;
        case "--chunks":
            chunkSize = i + 1 < args.Length && int.TryParse(args[i + 1], out var size) ? size : 512;
            if (i + 1 < args.Length && int.TryParse(args[i + 1], out _)) i++;
            break;
        case "--keep-headers":
            keepHeaders = true;
            break;
        case "--no-notes":
            noNotes = true;
            break;
        default:
            if (input != null) { Console.Error.WriteLine(Usage); return 2; }
            input = args[i];
            break;
    }
}

if (input == null)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var options = new DistillOptions { RemoveHeadersAndFooters = !keepHeaders, IncludeSlideNotes = !noNotes };
var extension = chunkSize != null ? ".jsonl" : ".md";

try
{
    if (!Directory.Exists(input))
    {
        var result = Render(Distiller.FromFile(input, options));
        if (output == null) Console.Out.Write(result);
        else File.WriteAllText(output, result);
        return 0;
    }

    if (output == null) throw new DistillException("Converting a folder needs an output folder (-o).");

    int done = 0, skipped = 0;
    foreach (var file in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
    {
        try
        {
            var target = Path.Combine(output, Path.ChangeExtension(Path.GetRelativePath(input, file), extension));
            var text = Render(Distiller.FromFile(file, options));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
            done++;
        }
        catch (DistillException e)
        {
            Console.Error.WriteLine($"skip {file}: {e.Message}");
            skipped++;
        }
    }
    Console.Error.WriteLine($"{done} converted, {skipped} skipped");
    return done == 0 && skipped > 0 ? 1 : 0;
}
catch (Exception e) when (e is DistillException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"distill: {e.Message}");
    return 1;
}

string Render(DistilledDocument doc)
{
    if (chunkSize == null) return doc.Markdown;
    var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    return string.Concat(doc.Chunk(chunkSize.Value).Select(c => JsonSerializer.Serialize(c, json) + "\n"));
}
