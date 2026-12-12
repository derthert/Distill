using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Distill.Readers;

internal static class XlsxReader
{
    private static readonly HashSet<uint> BuiltInDateFormats = new() { 14, 15, 16, 17, 18, 19, 20, 21, 22, 45, 46, 47 };

    public static DistilledDocument Read(Stream stream)
    {
        using var doc = SpreadsheetDocument.Open(stream, false);
        var workbook = doc.WorkbookPart ?? throw new DistillException("The file has no workbook.");
        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().Select(i => i.InnerText).ToArray() ?? Array.Empty<string>();
        var dateStyles = DateStyles(workbook.WorkbookStylesPart?.Stylesheet);

        var blocks = new List<Block>();
        int sheetCount = 0;
        foreach (var sheet in workbook.Workbook?.Sheets?.Elements<S.Sheet>() ?? Enumerable.Empty<S.Sheet>())
        {
            if (sheet.State?.Value == S.SheetStateValues.Hidden || sheet.State?.Value == S.SheetStateValues.VeryHidden) continue;
            if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part) continue;

            sheetCount++;
            var rows = ReadSheet(part, shared, dateStyles);
            blocks.Add(new Heading(2, sheet.Name?.Value ?? $"Sheet {sheetCount}") { Page = sheetCount });
            if (rows.Count > 0) blocks.Add(new Table(rows) { Page = sheetCount });
        }
        return new DistilledDocument(SourceFormat.Xlsx, blocks, sheetCount);
    }

    private static List<IReadOnlyList<string>> ReadSheet(WorksheetPart part, string[] shared, HashSet<uint> dateStyles)
    {
        var grid = new List<SortedDictionary<int, string>>();
        foreach (var row in (part.Worksheet?.Descendants<S.Row>() ?? Enumerable.Empty<S.Row>()))
        {
            var cells = new SortedDictionary<int, string>();
            int next = 0;
            foreach (var cell in row.Elements<S.Cell>())
            {
                int col = cell.CellReference?.Value is { } reference ? ColumnIndex(reference) : next;
                next = col + 1;
                var value = Value(cell, shared, dateStyles);
                if (value.Length > 0) cells[col] = value;
            }
            if (cells.Count > 0) grid.Add(cells);
        }
        if (grid.Count == 0) return new();

        int first = grid.Min(r => r.Keys.First());
        int last = grid.Max(r => r.Keys.Last());
        return grid
            .Select(r => (IReadOnlyList<string>)Enumerable.Range(first, last - first + 1).Select(c => r.GetValueOrDefault(c, "")).ToList())
            .ToList();
    }

    private static string Value(S.Cell cell, string[] shared, HashSet<uint> dateStyles)
    {
        var raw = cell.CellValue?.Text ?? "";
        var type = cell.DataType?.Value;

        if (type == S.CellValues.SharedString) return int.TryParse(raw, out var i) && i < shared.Length ? Inline.Normalize(shared[i]) : "";
        if (type == S.CellValues.InlineString) return Inline.Normalize(cell.InlineString?.InnerText ?? "");
        if (type == S.CellValues.Boolean) return raw == "1" ? "TRUE" : "FALSE";
        if (type == S.CellValues.String || type == S.CellValues.Error) return Inline.Normalize(raw);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return Inline.Normalize(raw);

        if (cell.StyleIndex?.Value is { } style && dateStyles.Contains(style) && number is > 0 and < 2958466)
        {
            var date = DateTime.FromOADate(number);
            return date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd") : date.ToString("yyyy-MM-dd HH:mm");
        }
        return number.ToString("G15", CultureInfo.InvariantCulture);
    }

    private static HashSet<uint> DateStyles(S.Stylesheet? stylesheet)
    {
        var custom = stylesheet?.NumberingFormats?.Elements<S.NumberingFormat>()
            .Where(f => f.NumberFormatId?.Value != null && LooksLikeDate(f.FormatCode?.Value))
            .Select(f => f.NumberFormatId!.Value)
            .ToHashSet() ?? new();

        var styles = new HashSet<uint>();
        uint index = 0;
        foreach (var format in stylesheet?.CellFormats?.Elements<S.CellFormat>() ?? Enumerable.Empty<S.CellFormat>())
        {
            var id = format.NumberFormatId?.Value ?? 0;
            if (BuiltInDateFormats.Contains(id) || custom.Contains(id)) styles.Add(index);
            index++;
        }
        return styles;
    }

    private static bool LooksLikeDate(string? code)
    {
        if (code == null) return false;
        // Drop quoted literals and [color]/[locale] sections before looking for date parts
        var bare = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]", "").ToLowerInvariant();
        return bare.Contains('y') || bare.Contains('d') || (bare.Contains('h') && bare.Contains('m'));
    }

    private static int ColumnIndex(string reference)
    {
        int index = 0;
        foreach (var c in reference)
        {
            if (!char.IsLetter(c)) break;
            index = index * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        }
        return index - 1;
    }
}
