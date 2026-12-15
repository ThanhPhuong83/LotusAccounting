using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Kết xuất PDF phía máy chủ (PDFsharp + MigraDoc, MIT). Font Roboto nhúng trong dll nên PDF hiển thị đúng tiếng Việt
/// trên mọi máy, kể cả máy chủ Linux không cài font.
/// </summary>
public static class Pdf
{
    public const string ContentType = "application/pdf";
    public const string FontName = "Roboto";
    public const int MaxRows = 10_000;

    private static readonly object InitLock = new();
    private static bool _ready;

    /// <summary>Đăng ký bộ phân giải font một lần cho cả tiến trình (PDFsharp không cho đặt lại).</summary>
    public static void EnsureFonts()
    {
        if (_ready) return;
        lock (InitLock)
        {
            if (_ready) return;
            if (GlobalFontSettings.FontResolver is not RobotoFontResolver)
                GlobalFontSettings.FontResolver = new RobotoFontResolver();
            _ready = true;
        }
    }

    internal static readonly NumberFormatInfo Vn = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NegativeSign = "-" };

    public static string Money(decimal v, int decimals = 0) => v.ToString(decimals == 0 ? "#,##0" : "#,##0." + new string('#', decimals), Vn);

    public static Document NewDocument(string title)
    {
        EnsureFonts();
        var doc = new Document();
        doc.Info.Title = title;
        doc.Info.Author = "Scarlet Sails ERP";
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = FontName;
        normal.Font.Size = 9;
        return doc;
    }

    public static Section AddPage(Document doc, bool landscape)
    {
        var s = doc.AddSection();
        s.PageSetup = doc.DefaultPageSetup.Clone();
        // Đặt thẳng kích thước khổ ngang (thay vì cờ Orientation — MigraDoc làm bằng /Rotate, MediaBox vẫn dọc).
        s.PageSetup.Orientation = Orientation.Portrait;
        s.PageSetup.PageWidth = Unit.FromMillimeter(landscape ? 297 : 210);
        s.PageSetup.PageHeight = Unit.FromMillimeter(landscape ? 210 : 297);
        s.PageSetup.LeftMargin = s.PageSetup.RightMargin = Unit.FromCentimeter(1.2);
        s.PageSetup.TopMargin = Unit.FromCentimeter(1.2);
        s.PageSetup.BottomMargin = Unit.FromCentimeter(1.4);
        s.PageSetup.FooterDistance = Unit.FromCentimeter(0.6);
        return s;
    }

    public static byte[] Render(Document doc, Action<PdfDocument>? post = null)
    {
        var r = new PdfDocumentRenderer { Document = doc };
        r.RenderDocument();
        post?.Invoke(r.PdfDocument);
        using var ms = new MemoryStream();
        r.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    /// <summary>Ghép nhiều tệp PDF thành một (in nhiều chứng từ).</summary>
    public static byte[] Merge(IEnumerable<byte[]> files)
    {
        using var output = new PdfDocument();
        foreach (var f in files)
        {
            using var ms = new MemoryStream(f);
            using var input = PdfSharp.Pdf.IO.PdfReader.Open(ms, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            foreach (var page in input.Pages) output.AddPage(page);
        }
        using var result = new MemoryStream();
        output.Save(result, false);
        return result.ToArray();
    }

    /// <summary>Chữ chìm chéo trang (bản nháp / bản thử) vẽ đè sau khi dựng.</summary>
    public static void Watermark(PdfDocument pdf, string text)
    {
        foreach (var page in pdf.Pages)
        {
            using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var w = page.Width.Point;
            var h = page.Height.Point;
            g.TranslateTransform(w / 2, h / 2);
            g.RotateTransform(-Math.Atan2(h, w) * 180 / Math.PI);
            var font = new XFont(FontName, 34, XFontStyleEx.Bold);
            var size = g.MeasureString(text, font);
            g.DrawString(text, font, new XSolidBrush(XColor.FromArgb(48, 200, 30, 30)), -size.Width / 2, size.Height / 4);
        }
    }

    // ================================================================ Bảng dữ liệu chung (cùng yêu cầu với Excel)

    private const double PxToPt = 0.75;

    /// <summary>Bảng PDF từ đúng các cột/dòng web đang hiển thị: tự chọn khổ ngang khi bảng rộng, co cột cho vừa trang.</summary>
    /// <param name="stamp">Dấu người xuất (236) ở chân trang; null = không ghi.</param>
    public static byte[] WriteTable(XlsxRequest req, string? companyName, DateTime now, string? stamp = null)
    {
        if (req.Columns is null || req.Columns.Count == 0) throw new ErpException("Không có cột để kết xuất.");
        if (req.Columns.Count > 60) throw new ErpException("PDF tối đa 60 cột — hãy dùng Excel cho bảng rộng hơn.");
        if ((req.Rows?.Count ?? 0) > MaxRows) throw new ErpException($"PDF tối đa {MaxRows:N0} dòng mỗi lần — hãy lọc bớt hoặc dùng Excel.");

        var doc = NewDocument(req.Title);
        var widths = req.Columns.Select(c => Math.Clamp(c.Width ?? 100, 40, 600) * PxToPt).ToArray();
        var natural = widths.Sum();
        const double portrait = 595.28 - 2 * 34.02, landscape = 841.89 - 2 * 34.02;
        var isLandscape = natural > portrait;
        var avail = isLandscape ? landscape : portrait;
        var scale = natural > avail ? avail / natural : 1;
        var fontSize = scale < 0.6 ? 6.5 : scale < 0.85 ? 7.5 : 8.5;
        doc.Styles[StyleNames.Normal]!.Font.Size = fontSize;

        var sec = AddPage(doc, isLandscape);
        var head = sec.AddParagraph();
        if (!string.IsNullOrWhiteSpace(companyName))
        {
            head.AddFormattedText(companyName.Trim(), TextFormat.Bold);
        }
        head.Format.Font.Size = 9;
        var title = sec.AddParagraph(req.Title.ToUpper(CultureInfo.GetCultureInfo("vi-VN")));
        title.Format.Font.Size = 13;
        title.Format.Font.Bold = true;
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.SpaceBefore = Unit.FromPoint(6);
        if (!string.IsNullOrWhiteSpace(req.Subtitle))
        {
            var sub = sec.AddParagraph(req.Subtitle);
            sub.Format.Alignment = ParagraphAlignment.Center;
            sub.Format.Font.Italic = true;
            sub.Format.Font.Size = 9;
        }
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);

        var t = sec.AddTable();
        t.Borders.Width = 0.4;
        t.Borders.Color = new Color(205, 209, 216);
        t.LeftPadding = t.RightPadding = Unit.FromPoint(2.5);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1.5);
        for (var c = 0; c < req.Columns.Count; c++)
        {
            var col = t.AddColumn(Unit.FromPoint(widths[c] * scale));
            col.Format.Alignment = Align(req.Columns[c].Type);
        }
        var hr = t.AddRow();
        hr.HeadingFormat = true;
        hr.Shading.Color = new Color(232, 239, 228);
        hr.Format.Font.Bold = true;
        hr.VerticalAlignment = VerticalAlignment.Center;
        for (var c = 0; c < req.Columns.Count; c++)
        {
            hr.Cells[c].AddParagraph(req.Columns[c].Title);
            hr.Cells[c].Format.Alignment = ParagraphAlignment.Center;
        }
        var i = 0;
        foreach (var r in req.Rows ?? [])
        {
            var row = t.AddRow();
            if (++i % 2 == 0) row.Shading.Color = new Color(246, 247, 249);
            for (var c = 0; c < req.Columns.Count && c < r.Count; c++)
                row.Cells[c].AddParagraph(Text(req.Columns[c].Type, r[c]));
        }
        if (req.Totals is { Count: > 0 } totals)
        {
            var row = t.AddRow();
            row.Format.Font.Bold = true;
            row.Shading.Color = new Color(240, 242, 236);
            for (var c = 0; c < req.Columns.Count && c < totals.Count; c++)
            {
                if (c == 0 && totals[0].ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    row.Cells[0].AddParagraph("Tổng cộng").Format.Alignment = ParagraphAlignment.Left;
                else
                    row.Cells[c].AddParagraph(Text(req.Columns[c].Type, totals[c]));
            }
        }

        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Font.Color = new Color(110, 116, 128);
        foot.AddText((stamp is null ? $"In lúc {now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}" : stamp) + $" · {Money(req.Rows?.Count ?? 0)} dòng");
        foot.AddTab();
        foot.AddText("Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();
        foot.Format.TabStops.AddTabStop(Unit.FromPoint(avail), TabAlignment.Right);
        return Render(doc);
    }

    private static ParagraphAlignment Align(string? type) => type switch
    {
        "money" or "number" => ParagraphAlignment.Right,
        "date" or "bool" => ParagraphAlignment.Center,
        _ => ParagraphAlignment.Left,
    };

    internal static string Text(string? type, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                var n = v.GetDecimal();
                if (type == "money") return n == 0 ? "" : Money(n);
                if (type == "number") return Money(n, 3);
                return n.ToString(CultureInfo.InvariantCulture);
            case JsonValueKind.True:
                return "x";
            case JsonValueKind.String:
                var s = v.GetString() ?? "";
                if (type == "date" && s.Length >= 10 && DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                if (type is "money" or "number" && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var m))
                    return type == "money" ? (m == 0 ? "" : Money(m)) : Money(m, 3);
                return s;
            default:
                return "";
        }
    }
}

/// <summary>Mọi họ font yêu cầu đều trả về Roboto nhúng (đậm / nghiêng theo kiểu).</summary>
public sealed class RobotoFontResolver : IFontResolver
{
    private static readonly Dictionary<string, byte[]> Cache = new();

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
        => new((isBold, isItalic) switch
        {
            (true, true) => "Roboto-BoldItalic",
            (true, false) => "Roboto-Bold",
            (false, true) => "Roboto-Italic",
            _ => "Roboto-Regular",
        });

    public byte[]? GetFont(string faceName)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(faceName, out var b)) return b;
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"font.{faceName}.ttf")
                ?? throw new InvalidOperationException($"Thiếu font nhúng {faceName}.");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return Cache[faceName] = ms.ToArray();
        }
    }
}
