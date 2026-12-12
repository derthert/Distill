using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace Distill.Readers;

/// <summary>Finds tables drawn with ruling lines: a grid of connected horizontal and vertical strokes.</summary>
internal static class RuledTables
{
    private const double Tolerance = 2;
    private const int MaxSegments = 3000;

    private sealed record Segment(double X1, double Y1, double X2, double Y2, bool Horizontal);

    public static List<TableDetector.Found> Find(IReadOnlyList<PdfPath> paths, IReadOnlyList<Line> lines)
    {
        var segments = Segments(paths);
        // Very busy vector art is a drawing, not a table
        if (segments.Count < 4 || segments.Count > MaxSegments) return new();

        var tables = new List<TableDetector.Found>();
        foreach (var grid in Connected(segments))
            if (Build(grid, lines) is { } table) tables.Add(table);
        return tables;
    }

    private static List<Segment> Segments(IReadOnlyList<PdfPath> paths)
    {
        var segments = new List<Segment>();
        foreach (var path in paths)
        {
            if (path.IsClipping || (!path.IsStroked && !path.IsFilled)) continue;
            foreach (var subpath in path)
            {
                if (subpath.IsDrawnAsRectangle && subpath.GetDrawnRectangle() is { } rect)
                {
                    AddRectangle(segments, rect, path.IsStroked);
                    continue;
                }
                foreach (var line in subpath.Commands.OfType<PdfSubpath.Line>())
                    AddLine(segments, line.From, line.To);
            }
        }
        return segments;
    }

    private static void AddLine(List<Segment> segments, PdfPoint a, PdfPoint b)
    {
        double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
        if (dy <= 1 && dx > 3) segments.Add(new(Math.Min(a.X, b.X), a.Y, Math.Max(a.X, b.X), a.Y, true));
        else if (dx <= 1 && dy > 3) segments.Add(new(a.X, Math.Min(a.Y, b.Y), a.X, Math.Max(a.Y, b.Y), false));
    }

    /// <summary>Thin filled rectangles are rules; stroked rectangles are cell borders; large fills are shading.</summary>
    private static void AddRectangle(List<Segment> segments, PdfRectangle rect, bool stroked)
    {
        double left = Math.Min(rect.Left, rect.Right), right = Math.Max(rect.Left, rect.Right);
        double bottom = Math.Min(rect.Bottom, rect.Top), top = Math.Max(rect.Bottom, rect.Top);
        double width = right - left, height = top - bottom;

        if (height <= 3 && width > 3) segments.Add(new(left, (top + bottom) / 2, right, (top + bottom) / 2, true));
        else if (width <= 3 && height > 3) segments.Add(new((left + right) / 2, bottom, (left + right) / 2, top, false));
        else if (stroked)
        {
            segments.Add(new(left, top, right, top, true));
            segments.Add(new(left, bottom, right, bottom, true));
            segments.Add(new(left, bottom, left, top, false));
            segments.Add(new(right, bottom, right, top, false));
        }
    }

    private static IEnumerable<List<Segment>> Connected(List<Segment> segments)
    {
        var parent = Enumerable.Range(0, segments.Count).ToArray();
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);

        for (int i = 0; i < segments.Count; i++)
            for (int j = i + 1; j < segments.Count; j++)
                if (Touch(segments[i], segments[j])) parent[Root(i)] = Root(j);

        return Enumerable.Range(0, segments.Count).GroupBy(Root).Select(g => g.Select(i => segments[i]).ToList());
    }

    private static bool Touch(Segment a, Segment b)
    {
        if (a.Horizontal == b.Horizontal)
        {
            // Collinear pieces of the same rule
            return a.Horizontal
                ? Math.Abs(a.Y1 - b.Y1) <= Tolerance && a.X1 <= b.X2 + Tolerance && b.X1 <= a.X2 + Tolerance
                : Math.Abs(a.X1 - b.X1) <= Tolerance && a.Y1 <= b.Y2 + Tolerance && b.Y1 <= a.Y2 + Tolerance;
        }
        var (h, v) = a.Horizontal ? (a, b) : (b, a);
        return v.X1 >= h.X1 - Tolerance && v.X1 <= h.X2 + Tolerance && h.Y1 >= v.Y1 - Tolerance && h.Y1 <= v.Y2 + Tolerance;
    }

    private static TableDetector.Found? Build(List<Segment> grid, IReadOnlyList<Line> lines)
    {
        var horizontal = grid.Where(s => s.Horizontal).ToList();
        var vertical = grid.Where(s => !s.Horizontal).ToList();
        if (horizontal.Count < 2 || vertical.Count < 1) return null;

        double left = grid.Min(s => s.X1), right = grid.Max(s => s.X2);
        double bottom = grid.Min(s => s.Y1), top = grid.Max(s => s.Y2);
        if (right - left < 30 || top - bottom < 10) return null;

        var xs = Cluster(vertical.Select(v => v.X1).Append(left).Append(right));
        var ys = Cluster(horizontal.Select(h => h.Y1).Append(top).Append(bottom));
        ys.Reverse();
        if (xs.Count < 3 || ys.Count < 3) return null;

        var cells = new List<string>[ys.Count - 1, xs.Count - 1];
        var used = new HashSet<Word>();
        foreach (var line in lines)
        {
            foreach (var word in line.Words)
            {
                var box = word.BoundingBox;
                double cx = (box.Left + box.Right) / 2, cy = (box.Top + box.Bottom) / 2;
                int column = Band(xs, cx, ascending: true), row = Band(ys, cy, ascending: false);
                if (column < 0 || row < 0) continue;
                (cells[row, column] ??= new()).Add(word.Text);
                used.Add(word);
            }
        }
        if (used.Count == 0) return null;

        var rows = new List<List<string>>();
        for (int r = 0; r < ys.Count - 1; r++)
        {
            var row = Enumerable.Range(0, xs.Count - 1).Select(c => cells[r, c] is { } words ? string.Join(" ", words) : "").ToList();
            if (row.Any(c => c.Length > 0)) rows.Add(row);
        }

        // Columns that are empty in every row come from decorative rules
        var keep = Enumerable.Range(0, xs.Count - 1).Where(c => rows.Any(r => r[c].Length > 0)).ToList();
        if (rows.Count < 2 || keep.Count < 2) return null;

        var result = rows.Select(r => (IReadOnlyList<string>)keep.Select(c => r[c]).ToList()).ToList();
        return new TableDetector.Found(result, used, top);
    }

    private static int Band(List<double> edges, double value, bool ascending)
    {
        for (int i = 0; i < edges.Count - 1; i++)
        {
            bool inside = ascending
                ? value >= edges[i] && value < edges[i + 1]
                : value <= edges[i] && value > edges[i + 1];
            if (inside) return i;
        }
        return -1;
    }

    private static List<double> Cluster(IEnumerable<double> values)
    {
        var result = new List<double>();
        foreach (var value in values.OrderBy(v => v))
        {
            if (result.Count > 0 && value - result[^1] <= Tolerance + 1) continue;
            result.Add(value);
        }
        return result;
    }
}
