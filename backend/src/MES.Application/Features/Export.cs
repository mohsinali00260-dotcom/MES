using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
namespace MES.Application;

public record Report(string Title, string[] Columns, List<object?[]> Rows);

public static class Export
{
    private static string Text(object? v) => v switch
    {
        null => "",
        DateTimeOffset d => d.UtcDateTime.ToString("yyyy-MM-dd HH:mm'Z'", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    public static byte[] Xlsx(Report report)
    {
        static string Cell(object? v)
        {
            if (v is int or long or decimal or double) return $"<c><v>{Text(v)}</v></c>";
            var s = new string(Text(v).Where(System.Xml.XmlConvert.IsXmlChar).Take(32000).ToArray());
            // Inline strings are never evaluated as formulas.
            return $"<c t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></is></c>";
        }
        var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        foreach (var row in report.Rows.Prepend(report.Columns.Cast<object?>().ToArray()))
            sheet.Append("<row>").Append(string.Concat(row.Select(Cell))).Append("</row>");
        sheet.Append("</sheetData></worksheet>");

        const string ns = "http://schemas.openxmlformats.org";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = $"<Types xmlns=\"{ns}/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>",
            ["_rels/.rels"] = $"<Relationships xmlns=\"{ns}/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{ns}/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
            ["xl/workbook.xml"] = $"<workbook xmlns=\"{ns}/spreadsheetml/2006/main\" xmlns:r=\"{ns}/officeDocument/2006/relationships\"><sheets><sheet name=\"Report\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
            ["xl/_rels/workbook.xml.rels"] = $"<Relationships xmlns=\"{ns}/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{ns}/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
            ["xl/worksheets/sheet1.xml"] = sheet.ToString()
        };
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (name, content) in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        return stream.ToArray();
    }

    /// <summary>Plain landscape table. Uses a built-in font, so only Latin-1 text renders.</summary>
    public static byte[] Pdf(Report report)
    {
        const int width = 160, linesPerPage = 56;
        var all = report.Rows.Select(r => r.Select(Text).ToArray()).ToList();
        var sizes = report.Columns.Select((c, i) => Math.Clamp(Math.Max(c.Length, all.Count == 0 ? 0 : all.Max(r => r[i].Length)), 4, 40)).ToArray();
        var scale = Math.Min(1.0, (double)(width - sizes.Length) / sizes.Sum());
        sizes = sizes.Select(s => Math.Max(3, (int)(s * scale))).ToArray();
        string Line(string[] cells) => string.Join(" ", cells.Select((c, i) =>
        {
            c = c.ReplaceLineEndings(" ");
            return (c.Length > sizes[i] ? c[..(sizes[i] - 1)] + "~" : c).PadRight(sizes[i]);
        }));
        static string Escape(string s) => new string(s.Select(c => c is >= ' ' and <= '~' or >= '\u00a0' and <= '\u00ff' ? c : '?').ToArray())
            .Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

        var header = Line(report.Columns);
        var pages = all.Select(Line).Chunk(linesPerPage).ToList();
        if (pages.Count == 0) pages.Add(["No data"]);

        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "", "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>" };
        var kids = new List<string>();
        for (var p = 0; p < pages.Count; p++)
        {
            var content = new StringBuilder("BT /F1 8 Tf 9 TL 36 560 Td ");
            foreach (var l in pages[p].Prepend(new string('-', header.Length)).Prepend(header).Prepend($"{report.Title}   (page {p + 1} of {pages.Count})"))
                content.Append('(').Append(Escape(l)).Append(") ' ");
            content.Append("ET");
            var pageId = objects.Count + 1;
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /Font << /F1 3 0 R >> >> /Contents {pageId + 1} 0 R >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
            kids.Add($"{pageId} 0 R");
        }
        objects[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids)}] /Count {kids.Count} >>";

        // Every character is below 256, so Latin-1 offsets equal character offsets.
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) pdf.Append($"{o:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }
}
