using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Distill.Tests;

/// <summary>Builds small sample documents in memory, so the tests need no binary fixtures.</summary>
internal static class Samples
{
    public static byte[] Docx()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = new W.Styles(
                Style("Heading1", "heading 1"),
                Style("Heading2", "heading 2"),
                Style("Quote", "Quote"));

            main.AddNewPart<NumberingDefinitionsPart>().Numbering = new W.Numbering(
                new W.AbstractNum(new W.Level(new W.NumberingFormat { Val = W.NumberFormatValues.Bullet }) { LevelIndex = 0 }) { AbstractNumberId = 1 },
                new W.AbstractNum(new W.Level(new W.NumberingFormat { Val = W.NumberFormatValues.Decimal }) { LevelIndex = 0 }) { AbstractNumberId = 2 },
                new W.NumberingInstance(new W.AbstractNumId { Val = 1 }) { NumberID = 1 },
                new W.NumberingInstance(new W.AbstractNumId { Val = 2 }) { NumberID = 2 });

            var link = main.AddHyperlinkRelationship(new Uri("https://example.com/terms"), true);

            main.Document = new W.Document(new W.Body(
                Para("Heading1", Run("Quarterly review")),
                Para(null, Run("Revenue grew "), Run("strongly", bold: true), Run(" this quarter.")),
                Para("Heading2", Run("Next steps")),
                ListPara(1, "Hire two engineers"),
                ListPara(2, "Close the audit"),
                ListPara(2, "Publish the report"),
                Para("Quote", Run("Numbers are unaudited.")),
                new W.Paragraph(new W.Run(new W.Text("Read the ")), new W.Hyperlink(new W.Run(new W.Text("terms"))) { Id = link.Id }),
                new W.Table(
                    Row("Region", "Revenue"),
                    Row("Europe", "1,200"),
                    Row("Asia", "980"))));
        }
        return ms.ToArray();
    }

    public static byte[] Xlsx()
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var workbook = doc.AddWorkbookPart();
            workbook.Workbook = new S.Workbook();
            workbook.AddNewPart<SharedStringTablePart>().SharedStringTable = new S.SharedStringTable(
                new S.SharedStringItem(new S.Text("Product")),
                new S.SharedStringItem(new S.Text("Widget")));
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = new S.Stylesheet(
                new S.CellFormats(new S.CellFormat(), new S.CellFormat { NumberFormatId = 14, ApplyNumberFormat = true }));

            var sheet = workbook.AddNewPart<WorksheetPart>();
            sheet.Worksheet = new S.Worksheet(new S.SheetData(
                new S.Row(Shared("A1", 0), Inline("B1", "Price"), Inline("C1", "Shipped")),
                new S.Row(Shared("A2", 1), Number("B2", "0.30000000000000004"), new S.Cell(new S.CellValue("46000")) { CellReference = "C2", StyleIndex = 1 })));

            var hidden = workbook.AddNewPart<WorksheetPart>();
            hidden.Worksheet = new S.Worksheet(new S.SheetData(new S.Row(Inline("A1", "secret"))));

            workbook.Workbook.AppendChild(new S.Sheets(
                new S.Sheet { Id = workbook.GetIdOfPart(sheet), SheetId = 1, Name = "Orders" },
                new S.Sheet { Id = workbook.GetIdOfPart(hidden), SheetId = 2, Name = "Hidden", State = S.SheetStateValues.Hidden }));
        }
        return ms.ToArray();
    }

    public static byte[] Pptx()
    {
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, DocumentFormat.OpenXml.PresentationDocumentType.Presentation))
        {
            var presentation = doc.AddPresentationPart();
            var slide = presentation.AddNewPart<SlidePart>("rId1");
            slide.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(
                Shape(P.PlaceholderValues.Title, "Roadmap"),
                Shape(P.PlaceholderValues.Body, "Ship version one", "Collect feedback"),
                Shape(null, "Questions welcome"))));
            slide.AddNewPart<NotesSlidePart>().NotesSlide = new P.NotesSlide(new P.CommonSlideData(new P.ShapeTree(
                Shape(P.PlaceholderValues.Body, "Mention the launch date"))));

            presentation.Presentation = new P.Presentation(new P.SlideIdList(new P.SlideId { Id = 256, RelationshipId = "rId1" }));
        }
        return ms.ToArray();
    }

    /// <summary>Three A4 pages with a running header and footer, headings, a table and a list.</summary>
    public static byte[] Pdf()
    {
        var builder = new PdfDocumentBuilder();
        var regular = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        for (int n = 1; n <= 3; n++)
        {
            var page = builder.AddPage(PageSize.A4);
            page.AddText("ACME Corporation Annual Report", 9, new PdfPoint(50, 815), regular);
            page.AddText($"Page {n} of 3", 9, new PdfPoint(270, 30), regular);

            if (n == 1)
            {
                page.AddText("Annual Report 2026", 24, new PdfPoint(50, 740), bold);
                page.AddText("This year the company expanded into two new markets and grew", 11, new PdfPoint(50, 700), regular);
                page.AddText("revenue across every region while keeping costs flat.", 11, new PdfPoint(50, 686), regular);
                page.AddText("Revenue by region", 16, new PdfPoint(50, 640), bold);

                double y = 610;
                foreach (var (region, q1, q2) in new[] { ("Region", "Q1", "Q2"), ("Europe", "1,200", "1,350"), ("Asia", "980", "1,105"), ("Americas", "1,540", "1,610") })
                {
                    page.AddText(region, 11, new PdfPoint(50, y), regular);
                    page.AddText(q1, 11, new PdfPoint(220, y), regular);
                    page.AddText(q2, 11, new PdfPoint(380, y), regular);
                    y -= 16;
                }

                page.AddText("Highlights", 16, new PdfPoint(50, 520), bold);
                page.AddText("\u2022 Opened offices in Lisbon and Seoul", 11, new PdfPoint(50, 495), regular);
                page.AddText("\u2022 Launched the partner program", 11, new PdfPoint(50, 480), regular);
            }
            else
            {
                page.AddText($"Section {n}", 16, new PdfPoint(50, 740), bold);
                page.AddText($"Details for section {n} follow in plain prose.", 11, new PdfPoint(50, 700), regular);
            }
        }
        return builder.Build();
    }

    private static W.Style Style(string id, string name) =>
        new(new W.StyleName { Val = name }) { StyleId = id, Type = W.StyleValues.Paragraph };

    private static W.Paragraph Para(string? style, params W.Run[] runs)
    {
        var p = new W.Paragraph();
        if (style != null) p.AppendChild(new W.ParagraphProperties(new W.ParagraphStyleId { Val = style }));
        foreach (var run in runs) p.AppendChild(run);
        return p;
    }

    private static W.Paragraph ListPara(int numId, string text) => new(
        new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = numId })),
        Run(text));

    private static W.Run Run(string text, bool bold = false)
    {
        var run = new W.Run();
        if (bold) run.AppendChild(new W.RunProperties(new W.Bold()));
        run.AppendChild(new W.Text(text) { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve });
        return run;
    }

    private static W.TableRow Row(params string[] cells) =>
        new(cells.Select(c => new W.TableCell(new W.Paragraph(new W.Run(new W.Text(c))))));

    private static S.Cell Shared(string reference, int index) =>
        new(new S.CellValue(index.ToString())) { CellReference = reference, DataType = S.CellValues.SharedString };

    private static S.Cell Inline(string reference, string text) =>
        new(new S.InlineString(new S.Text(text))) { CellReference = reference, DataType = S.CellValues.InlineString };

    private static S.Cell Number(string reference, string value) =>
        new(new S.CellValue(value)) { CellReference = reference };

    private static P.Shape Shape(P.PlaceholderValues? placeholder, params string[] paragraphs)
    {
        var app = new P.ApplicationNonVisualDrawingProperties();
        if (placeholder != null) app.AppendChild(new P.PlaceholderShape { Type = placeholder });
        return new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2, Name = "shape" }, new P.NonVisualShapeDrawingProperties(), app),
            new P.ShapeProperties(),
            new P.TextBody(paragraphs.Select(t => (DocumentFormat.OpenXml.OpenXmlElement)new A.Paragraph(new A.Run(new A.Text(t)))).Prepend(new A.BodyProperties())));
    }
}
