using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Đếm dòng và đóng dấu người xuất lên tệp Excel / PDF đã dựng sẵn (237) — dùng cho các điểm xuất riêng
/// (BCTC, tờ khai, bảng kê, sao lưu Excel...) không đi qua bộ xuất bảng chung.
/// </summary>
public static class ExportStamp
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>Phần tử con của worksheet đứng SAU headerFooter theo lược đồ OOXML — headerFooter mới phải chèn trước phần tử đầu tiên trong số này.</summary>
    private static readonly HashSet<string> AfterHeaderFooter =
    [
        "rowBreaks", "colBreaks", "customProperties", "cellWatches", "ignoredErrors", "smartTags", "drawing", "legacyDrawing",
        "legacyDrawingHF", "drawingHF", "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst",
    ];

    private static bool IsWorksheet(string name)
        => name.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
           && !name.Contains("/_rels/", StringComparison.OrdinalIgnoreCase);

    private static XmlReaderSettings ReaderSettings => new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = false };

    /// <summary>Tổng số dòng (phần tử &lt;row&gt; trong sheetData) của mọi trang tính.</summary>
    public static long XlsxRows(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        long n = 0;
        foreach (var e in zip.Entries.Where(e => IsWorksheet(e.FullName)))
        {
            using var r = XmlReader.Create(e.Open(), ReaderSettings);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "row" && r.NamespaceURI == Main) n++;
        }
        return n;
    }

    /// <summary>
    /// Ghi dấu người xuất vào phần trái chân trang in của mọi trang tính. Có sẵn chân trang → giữ nội dung cũ, thêm dấu vào phần trái
    /// (cả chân trang trang chẵn / trang đầu nếu có); chưa có → chèn headerFooter đúng vị trí theo lược đồ. Các phần khác của tệp giữ nguyên.
    /// </summary>
    public static byte[] XlsxStamp(byte[] xlsx, string stamp)
    {
        using var src = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        var output = new MemoryStream();
        using (var dst = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var e in src.Entries)
            {
                var ne = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                ne.LastWriteTime = e.LastWriteTime;
                using var outS = ne.Open();
                using var inS = e.Open();
                if (IsWorksheet(e.FullName)) StampSheet(inS, outS, stamp);
                else inS.CopyTo(outS);
            }
        }
        return output.ToArray();
    }

    private static void StampSheet(Stream input, Stream output, string stamp)
    {
        using var r = XmlReader.Create(input, ReaderSettings);
        using var w = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false });
        var done = false;
        r.MoveToContent();
        if (r.LocalName != "worksheet" || r.NamespaceURI != Main) { w.WriteNode(r, true); return; }
        w.WriteStartDocument(true);
        var prefix = r.Prefix;
        // Mở thẻ worksheet kèm mọi khai báo namespace / thuộc tính.
        w.WriteStartElement(r.Prefix, r.LocalName, r.NamespaceURI);
        w.WriteAttributes(r, true);
        if (r.IsEmptyElement) { WriteHeaderFooter(w, prefix, stamp); w.WriteEndElement(); return; }
        r.Read();
        while (!r.EOF)
        {
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == 0)
            {
                if (!done) WriteHeaderFooter(w, prefix, stamp);
                w.WriteEndElement();
                r.Read();
                continue;
            }
            if (r.NodeType == XmlNodeType.Element && r.Depth == 1)
            {
                if (r.LocalName == "headerFooter" && r.NamespaceURI == Main && !done)
                {
                    var el = (XElement)XNode.ReadFrom(r);
                    MergeFooter(el, stamp);
                    el.WriteTo(w);
                    done = true;
                    continue;
                }
                if (!done && r.NamespaceURI == Main && AfterHeaderFooter.Contains(r.LocalName))
                {
                    WriteHeaderFooter(w, prefix, stamp);
                    done = true;
                }
                w.WriteNode(r, true);
                continue;
            }
            if (r.Depth >= 1) { w.WriteNode(r, true); continue; }
            r.Read();
        }
        w.WriteEndDocument();
    }

    private static void WriteHeaderFooter(XmlWriter w, string? prefix, string stamp)
    {
        w.WriteStartElement(prefix, "headerFooter", Main);
        w.WriteStartElement(prefix, "oddFooter", Main);
        w.WriteString(SetLeft("", stamp));
        w.WriteEndElement();
        w.WriteEndElement();
    }

    /// <summary>Thêm dấu vào chân trang lẻ (tạo nếu chưa có) và chân trang chẵn / trang đầu nếu tệp đã khai báo.</summary>
    internal static void MergeFooter(XElement hf, string stamp)
    {
        XName N(string n) => XName.Get(n, Main);
        var odd = hf.Element(N("oddFooter"));
        if (odd is null)
        {
            odd = new XElement(N("oddFooter"), "");
            var oddHeader = hf.Element(N("oddHeader"));
            if (oddHeader is not null) oddHeader.AddAfterSelf(odd); else hf.AddFirst(odd);
        }
        odd.Value = SetLeft(odd.Value, stamp);
        foreach (var n in new[] { "evenFooter", "firstFooter" })
            if (hf.Element(N(n)) is { } f) f.Value = SetLeft(f.Value, stamp);
    }

    /// <summary>
    /// Đặt dấu vào phần trái (&amp;L) của chuỗi chân trang Excel; phần trái đã có chữ thì dấu xuống dòng mới bên dưới.
    /// "&amp;&amp;" là ký tự &amp; thật; &amp;L / &amp;C / &amp;R mở phần trái / giữa / phải; mã khác (&amp;P, &amp;"Arial,Bold", &amp;8...) giữ nguyên.
    /// </summary>
    public static string SetLeft(string footer, string stamp)
    {
        var parts = new Dictionary<char, StringBuilder> { ['L'] = new(), ['C'] = new(), ['R'] = new() };
        var cur = 'C'; // chữ không có mã phần mặc định nằm giữa
        for (var i = 0; i < footer.Length; i++)
        {
            var ch = footer[i];
            if (ch == '&' && i + 1 < footer.Length)
            {
                var nx = footer[i + 1];
                if (nx is 'L' or 'C' or 'R' or 'l' or 'c' or 'r')
                {
                    cur = char.ToUpperInvariant(nx);
                    i++;
                    continue;
                }
                parts[cur].Append(ch).Append(nx);
                i++;
                continue;
            }
            parts[cur].Append(ch);
        }
        var esc = stamp.Replace("&", "&&");
        var left = parts['L'].ToString();
        parts['L'].Clear().Append(left.Length == 0 ? esc : left + "\n" + esc);
        var sb = new StringBuilder();
        foreach (var k in "LCR")
            if (parts[k].Length > 0) sb.Append('&').Append(k).Append(parts[k]);
        return sb.ToString();
    }

    /// <summary>Ghi dấu người xuất (chữ xám nhỏ) ở góc dưới bên trái mọi trang PDF.</summary>
    public static byte[] PdfStamp(byte[] pdf, string stamp)
    {
        Pdf.EnsureFonts();
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify);
        var font = new XFont(Pdf.FontName, 7, XFontStyleEx.Regular);
        var brush = new XSolidBrush(XColor.FromArgb(160, 90, 90, 90));
        foreach (var page in doc.Pages)
        {
            using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            g.DrawString(stamp, font, brush, new XPoint(20, page.Height.Point - 10));
        }
        using var ms = new MemoryStream();
        doc.Save(ms, false);
        return ms.ToArray();
    }
}
