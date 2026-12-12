namespace Distill.Mcp;

/// <summary>Opens documents for the tools: checks allowed folders and keeps the last few results.</summary>
internal static class Library
{
    private const int CacheSize = 8;
    private static readonly LinkedList<(string Key, DistilledDocument Doc)> Cache = new();
    private static readonly object Gate = new();

    public static IReadOnlyList<string> Roots { get; set; } = Array.Empty<string>();

    public static DistilledDocument Open(string path)
    {
        var full = Resolve(path);
        var key = full + "|" + File.GetLastWriteTimeUtc(full).Ticks;

        lock (Gate)
        {
            var hit = Cache.FirstOrDefault(e => e.Key == key);
            if (hit.Doc != null) return hit.Doc;
        }

        DistilledDocument doc;
        try { doc = Distiller.FromFile(full); }
        catch (DistillException e) { throw new ToolError(e.Message); }

        lock (Gate)
        {
            Cache.AddFirst((key, doc));
            while (Cache.Count > CacheSize) Cache.RemoveLast();
        }
        return doc;
    }

    public static string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ToolError("A file path is required.");
        var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));

        if (Roots.Count > 0 && !Roots.Any(root => IsInside(full, root)))
            throw new ToolError($"'{full}' is outside the folders this server may read: {string.Join(", ", Roots)}.");
        if (!File.Exists(full)) throw new ToolError($"File not found: {full}");
        return full;
    }

    private static bool IsInside(string path, string root)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, comparison);
    }
}

internal static class Arguments
{
    public static IReadOnlyList<string> Roots(string[] args)
    {
        var roots = new List<string>();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--root") roots.Add(Path.GetFullPath(args[++i]));
        return roots;
    }
}
