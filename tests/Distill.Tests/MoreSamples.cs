using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using P = DocumentFormat.OpenXml.Presentation;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Distill.Tests;

internal static class MoreSamples
{
    /// <summary>
    /// Two pages laid out like a consolidated law: centred part titles, bold "Article N -" labels, lettered
    /// clauses whose wrapped lines return to the margin, raised footnote marks and footnotes at the foot.
    /// </summary>
    public static byte[] LawPdf()
    {
        var builder = new PdfDocumentBuilder();
        var regular = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        var italic = builder.AddStandard14Font(Standard14Font.HelveticaOblique);

        var one = builder.AddPage(PageSize.A4);
        one.AddText("CUSTOMS ACT", 12, new PdfPoint(269, 760), bold);
        one.AddText("1", 8, new PdfPoint(360, 765), regular);
        one.AddText("FIRST PART", 12, new PdfPoint(278, 720), bold);
        one.AddText("General Provisions", 12, new PdfPoint(259, 703), bold);
        one.AddText("Article 1 -", 12, new PdfPoint(106, 670), bold);
        one.AddText("This Act sets the customs rules for goods that enter or leave the customs", 12, new PdfPoint(168, 670), regular);
        one.AddText("territory and for the vehicles that carry them.", 12, new PdfPoint(71, 653), regular);
        one.AddText("Article 2 -", 12, new PdfPoint(106, 620), bold);
        one.AddText("In this Act;", 12, new PdfPoint(168, 620), regular);
        one.AddText("a) \"Office\" means any unit of the customs administration that carries out the", 12, new PdfPoint(106, 603), regular);
        one.AddText("formalities laid down in the customs rules;", 12, new PdfPoint(71, 586), regular);
        one.AddText("2", 8, new PdfPoint(305, 591), regular);
        one.AddText("b) \"Person\" means a natural or legal person and any association of persons that", 12, new PdfPoint(106, 569), regular);
        one.AddText("may perform legal acts although it lacks the status of a legal person;", 12, new PdfPoint(71, 552), regular);
        one.DrawLine(new PdfPoint(71, 130), new PdfPoint(220, 130), 0.5);
        one.AddText("1", 6, new PdfPoint(71, 116), italic);
        one.AddText("Consolidated text as amended on 2/6/2026.", 10, new PdfPoint(76, 112), italic);
        one.AddText("2", 6, new PdfPoint(71, 100), italic);
        one.AddText("Amended by Act 5911 of 18/6/2009, which replaced the word", 10, new PdfPoint(76, 96), italic);
        one.AddText("\"department\" with \"office\".", 10, new PdfPoint(71, 84), italic);

        var two = builder.AddPage(PageSize.A4);
        two.AddText("Article 3 -", 12, new PdfPoint(106, 760), bold);
        two.AddText("(Repealed: 18/6/2009-5911/68)", 12, new PdfPoint(168, 760), regular);
        return builder.Build();
    }

    /// <summary>
    /// A register of numbered records without ruling lines: the description wraps alone for several lines after the
    /// other columns are done, record 3 has no code, and the table runs on to a second page.
    /// </summary>
    public static byte[] RecordTablePdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        void Record(PdfPageBuilder page, double y, string number, string[] description, string? code, string rationale)
        {
            page.AddText(number, 10, new PdfPoint(74, y), font);
            for (int i = 0; i < description.Length; i++) page.AddText(description[i], 10, new PdfPoint(98, y - i * 12.5), font);
            if (code != null) page.AddText(code, 10, new PdfPoint(330, y), font);
            page.AddText(rationale, 10, new PdfPoint(430, y), font);
        }

        var one = builder.AddPage(PageSize.A4);
        one.AddText("Classification decisions", 14, new PdfPoint(71, 780), bold);
        one.AddText("No", 10, new PdfPoint(71, 740), bold);
        one.AddText("Product description", 10, new PdfPoint(140, 740), bold);
        one.AddText("Code", 10, new PdfPoint(330, 740), bold);
        one.AddText("Rationale", 10, new PdfPoint(430, 740), bold);
        Record(one, 715, "1.", new[] { "Product called Banana Cream in the", "form of banana-shaped foam pieces", "covered with a cocoa coating. It is put", "up for retail sale in 255 g packs." }, "1806.90", "GIRs 1 and 6");
        Record(one, 655, "2.", new[] { "Preparation used in animal feeding, in", "the form of a free-flowing powder" }, "2309.90", "GIRs 1 and 6");
        Record(one, 620, "3.", new[] { "Classification of the 253 products of", "the INN List 132" }, null, "GIRs 1");
        Record(one, 585, "4.", new[] { "Horizontal freezer with sliding doors", "that can operate in three modes:", "1. Freezer", "2. Cooler" }, "8418.30", "GIRs 1 and 6");

        var two = builder.AddPage(PageSize.A4);
        Record(two, 780, "5.", new[] { "Display panel consisting of a liquid", "crystal module and a driver board" }, "8524.99", "GIRs 1 and 6");
        Record(two, 745, "6.", new[] { "Aluminium rondel, stamped and", "annealed" }, "7606.91", "GIRs 1 and 6");
        two.AddText("Requests should be sent to the secretariat by the end of the month.", 10, new PdfPoint(71, 690), font);
        return builder.Build();
    }

    /// <summary>
    /// A consolidated regulation: parts and chapters set alike in centred bold, a bracketed raised endnote reference,
    /// two adjacent raised footnote marks, and endnotes listed at the end with a hanging indent.
    /// </summary>
    public static byte[] RegulationPdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        var one = builder.AddPage(PageSize.A4);
        void Centred(string text, double y) => one.AddText(text, 11, new PdfPoint(297 - text.Length * 3.4, y), bold);
        Centred("CUSTOMS REGULATION", 790);
        Centred("PART I", 755);
        Centred("General Provisions", 735);
        Centred("CHAPTER I", 702);
        Centred("Aim and Scope", 682);
        one.AddText("ARTICLE 1 -", 11, new PdfPoint(99, 650), bold);
        one.AddText("(1) This Regulation sets out how the customs rules are applied to goods", 11, new PdfPoint(168, 650), font);
        one.AddText("and persons. (Amended:OG-1/2/2024)", 11, new PdfPoint(71, 636), font);
        one.AddText("(1)", 7, new PdfPoint(258, 640), font);
        Centred("CHAPTER II", 622);
        Centred("Definitions", 602);
        one.AddText("ARTICLE 2 -", 11, new PdfPoint(99, 570), bold);
        one.AddText("(1) In this Regulation the terms of the Customs Act apply as defined.", 11, new PdfPoint(168, 570), font);
        Centred("PART II", 548);
        Centred("Final Provisions", 528);
        Centred("CHAPTER I", 495);
        Centred("Entry into Force", 475);
        one.AddText("ARTICLE 3 -", 11, new PdfPoint(99, 443), bold);
        one.AddText("(2)", 7, new PdfPoint(473, 447), font);
        one.AddText("(1) This Regulation enters into force on the date of publication.", 11, new PdfPoint(168, 443), font);
        one.AddText("(2)", 7, new PdfPoint(99, 404), font);
        one.AddText("This change enters into force thirty days after its publication in the", 11, new PdfPoint(113, 400), font);
        one.AddText("Official Gazette.", 11, new PdfPoint(71, 386), font);
        one.AddText("(1)", 7, new PdfPoint(99, 374), font);
        one.AddText("This change enters into force on the first day of the next year.", 11, new PdfPoint(113, 370), font);
        return builder.Build();
    }

    /// <summary>A two-row table drawn with ruling lines; one cell wraps onto a second line.</summary>
    public static byte[] RuledTablePdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        page.AddText("Shipping notes", 16, new PdfPoint(50, 740), font);
        foreach (var y in new[] { 700.0, 680, 636 }) page.DrawLine(new PdfPoint(50, y), new PdfPoint(400, y), 0.8);
        foreach (var x in new[] { 50.0, 200, 400 }) page.DrawLine(new PdfPoint(x, 636), new PdfPoint(x, 700), 0.8);

        page.AddText("Item", 10, new PdfPoint(55, 686), font);
        page.AddText("Notes", 10, new PdfPoint(205, 686), font);
        page.AddText("Widget", 10, new PdfPoint(55, 664), font);
        page.AddText("Ships in two boxes", 10, new PdfPoint(205, 664), font);
        page.AddText("and needs assembly", 10, new PdfPoint(205, 650), font);
        page.AddText("Questions go to the warehouse team.", 10, new PdfPoint(50, 600), font);
        return builder.Build();
    }

    public static byte[] PdfWithPicture()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Quarterly chart", 16, new PdfPoint(50, 760), font);
        page.AddPng(Png(64, 40), new PdfRectangle(50, 560, 306, 720));
        page.AddText("Revenue rose in every quarter.", 11, new PdfPoint(50, 520), font);
        return builder.Build();
    }

    /// <summary>A page that holds only a picture, like a scanned letter.</summary>
    public static byte[] ScannedPdf()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4).AddPng(Png(80, 100), new PdfRectangle(0, 0, 595, 842));
        return builder.Build();
    }

    public static byte[] DocxWithPicture()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var image = main.AddImagePart(ImagePartType.Png);
            using (var data = new MemoryStream(Png(32, 32))) image.FeedData(data);

            var drawing = new W.Drawing(new DW.Inline(
                new DW.Extent { Cx = 914400, Cy = 914400 },
                new DW.DocProperties { Id = 1, Name = "Picture 1", Description = "Company logo" },
                new A.Graphic(new A.GraphicData(new A.Blip { Embed = main.GetIdOfPart(image) }) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })));

            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(new W.Text("Our logo: ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }), new W.Run(drawing))));
        }
        return ms.ToArray();
    }

    public static byte[] PptxWithPictures()
    {
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, DocumentFormat.OpenXml.PresentationDocumentType.Presentation))
        {
            var presentation = doc.AddPresentationPart();
            var slide = presentation.AddNewPart<SlidePart>("rId1");
            var image = slide.AddImagePart(ImagePartType.Png);
            using (var data = new MemoryStream(Png(48, 48))) image.FeedData(data);
            var id = slide.GetIdOfPart(image);

            P.Picture Picture(uint shapeId) => new(
                new P.NonVisualPictureProperties(
                    new P.NonVisualDrawingProperties { Id = shapeId, Name = "Picture", Description = "Team photo" },
                    new P.NonVisualPictureDrawingProperties(),
                    new P.ApplicationNonVisualDrawingProperties()),
                new P.BlipFill(new A.Blip { Embed = id }),
                new P.ShapeProperties());

            slide.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(Picture(2), Picture(3))));
            presentation.Presentation = new P.Presentation(new P.SlideIdList(new P.SlideId { Id = 256, RelationshipId = "rId1" }));
        }
        return ms.ToArray();
    }

    public static byte[] Epub() => Zip(
        ("mimetype", "application/epub+zip"),
        ("META-INF/container.xml", """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """),
        ("OEBPS/content.opf", """
            <?xml version="1.0"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>Field Guide</dc:title></metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                <item id="c1" href="text/chapter%201.xhtml" media-type="application/xhtml+xml"/>
                <item id="c2" href="text/chapter2.xhtml" media-type="application/xhtml+xml"/>
              </manifest>
              <spine><itemref idref="nav"/><itemref idref="c1"/><itemref idref="c2"/></spine>
            </package>
            """),
        ("OEBPS/nav.xhtml", "<html><body><nav><ol><li>Contents</li></ol></nav></body></html>"),
        ("OEBPS/text/chapter 1.xhtml", "<html><body><header><h1>Birds</h1></header><p>Look up at dawn.</p></body></html>"),
        ("OEBPS/text/chapter2.xhtml", "<html><body><h1>Trees</h1><ul><li>Oak</li><li>Pine</li></ul></body></html>"));

    public static byte[] Odt() => Zip(
        ("mimetype", "application/vnd.oasis.opendocument.text"),
        ("content.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <office:document-content
                xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0"
                xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
                xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"
                xmlns:xlink="http://www.w3.org/1999/xlink">
              <office:automatic-styles>
                <style:style style:name="T1" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
                <text:list-style style:name="L1"><text:list-level-style-number text:level="1"/></text:list-style>
              </office:automatic-styles>
              <office:body><office:text>
                <text:h text:outline-level="1">Launch plan</text:h>
                <text:p>We ship <text:span text:style-name="T1">on Monday</text:span>. See <text:a xlink:href="https://example.com/plan">the plan</text:a>.</text:p>
                <text:list text:style-name="L1">
                  <text:list-item><text:p>Freeze code</text:p></text:list-item>
                  <text:list-item><text:p>Tag release</text:p></text:list-item>
                </text:list>
                <table:table>
                  <table:table-row><table:table-cell><text:p>Owner</text:p></table:table-cell><table:table-cell><text:p>Task</text:p></table:table-cell><table:table-cell table:number-columns-repeated="20"/></table:table-row>
                  <table:table-row><table:table-cell><text:p>Mia</text:p></table:table-cell><table:table-cell><text:p>Notes</text:p></table:table-cell></table:table-row>
                </table:table>
              </office:text></office:body>
            </office:document-content>
            """));

    public const string Rtf = """
        {\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0 Arial;}}{\*\generator Test;}
        \pard\outlinelevel0\b Project notes\b0\par
        \pard Caf\'e9 opens at 9 \u8364? daily. \b Bold\b0  word.\par
        {\listtext\'95\tab}\pard\ls1\ilvl0 First item\par
        {\listtext\'95\tab}\pard\ls1\ilvl0 Second item\par
        \pard\trowd\cellx2000\cellx4000\intbl Name\cell Role\cell\row
        \trowd\cellx2000\cellx4000\intbl Ada\cell Engineer\cell\row
        \pard After table.\par}
        """;

    /// <summary>A tiny RGB gradient PNG, encoded by hand so the tests need no imaging library.</summary>
    public static byte[] Png(int width, int height)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++) { raw.WriteByte((byte)(x * 4)); raw.WriteByte((byte)(y * 2)); raw.WriteByte(160); }
        }

        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(z);

        var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var header = new byte[13];
        BigEndian(header, 0, width);
        BigEndian(header, 4, height);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, data.Length);
        png.Write(length);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc32(body));
        png.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static void BigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name, name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open());
                writer.Write(content);
            }
        }
        return ms.ToArray();
    }
}
