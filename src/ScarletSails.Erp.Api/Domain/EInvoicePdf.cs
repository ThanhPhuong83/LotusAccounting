using System.Globalization;
using System.Xml.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Trạng thái lấy từ CSDL (XML lưu không chứa mã CQT / mã tra cứu / trạng thái huỷ).</summary>
public sealed record EInvoicePdfMeta(string Status, string Environment, string? TaxAuthCode, string? LookupCode, string? ProviderName, string? CancelReason);

/// <summary>
/// Bản thể hiện (PDF) của hoá đơn điện tử, dựng từ đúng XML đã lưu để hai bản không lệch nhau.
/// Bản nháp, bản môi trường thử và hoá đơn đã huỷ có chữ chìm chéo trang.
/// </summary>
public static class EInvoicePdf
{
    private static readonly Color Ink = new(16, 20, 28);
    private static readonly Color Muted = new(95, 104, 117);
    private static readonly Color Line = new(205, 209, 216);
    private static readonly Color HeadBg = new(232, 239, 228);

    public static string? WatermarkText(EInvoicePdfMeta m) => m.Status switch
    {
        "cancelled" => "ĐÃ HUỶ",
        "replaced" => "ĐÃ BỊ THAY THẾ",
        "draft" or "error" => "BẢN NHÁP – CHƯA PHÁT HÀNH",
        _ when m.Environment != "production" => "BẢN THỬ – KHÔNG CÓ GIÁ TRỊ PHÁP LÝ",
        _ => null,
    };

    public static byte[] Render(string xml, EInvoicePdfMeta meta)
    {
        var root = XDocument.Parse(xml).Root ?? throw new ErpException("XML hoá đơn rỗng.");
        var data = root.Element("DLHDon") ?? throw new ErpException("XML hoá đơn thiếu DLHDon.");
        var tt = data.Element("TTChung")!;
        if (tt.Element("KHMSHDon")?.Value.Trim() == EInvoiceStockRules.Template) return RenderStock(data, meta);
        var nd = data.Element("NDHDon")!;
        var seller = nd.Element("NBan")!;
        var buyer = nd.Element("NMua")!;
        var pay = nd.Element("TToan")!;
        string V(XElement? e, string name) => e?.Element(name)?.Value.Trim() ?? "";
        decimal D(XElement? e, string name) => decimal.TryParse(V(e, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;

        var template = V(tt, "KHMSHDon");
        var vat = template == "1";
        var no = V(tt, "SHDon");
        var date = DateTime.TryParseExact(V(tt, "NLap"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var nl) ? nl : (DateTime?)null;
        var currency = V(tt, "DVTTe");
        var md = currency is "" or "VND" ? 0 : 2;   // số lẻ của tiền theo loại tiền hoá đơn

        var doc = Pdf.NewDocument($"Hoá đơn {template}{V(tt, "KHHDon")} số {no}");
        var sec = Pdf.AddPage(doc, false);
        const double width = 595.28 - 2 * 34.02;

        // --- Người bán + ký hiệu
        var top = sec.AddTable();
        top.AddColumn(Unit.FromPoint(width * 0.64));
        top.AddColumn(Unit.FromPoint(width * 0.36));
        var tr = top.AddRow();
        var left = tr.Cells[0];
        var sname = left.AddParagraph(V(seller, "Ten").ToUpper(CultureInfo.GetCultureInfo("vi-VN")));
        sname.Format.Font.Bold = true;
        sname.Format.Font.Size = 11;
        sname.Format.Font.Color = new Color(67, 83, 35);
        Info(left, "Mã số thuế", V(seller, "MST"), bold: true);
        Info(left, "Địa chỉ", V(seller, "DChi"));
        if (V(seller, "SDThoai") is { Length: > 0 } sp) Info(left, "Điện thoại", sp);
        if (V(seller, "DCTDTu") is { Length: > 0 } se) Info(left, "Email", se);
        var right = tr.Cells[1];
        right.Format.Alignment = ParagraphAlignment.Right;
        Info(right, "Mẫu số", template);
        Info(right, "Ký hiệu", V(tt, "KHHDon"), bold: true);
        var noP = right.AddParagraph();
        noP.AddText("Số: ");
        noP.AddFormattedText(no.Length == 0 ? "(chưa cấp)" : no.PadLeft(8, '0'), new Font { Bold = true, Size = 12, Color = new Color(180, 35, 24) });

        // --- Tiêu đề
        var title = sec.AddParagraph(V(tt, "THDon").ToUpper(CultureInfo.GetCultureInfo("vi-VN")));
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 15;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(12);
        var sub = sec.AddParagraph("(Bản thể hiện của hoá đơn điện tử)");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.Font.Color = Muted;
        var dp = sec.AddParagraph(date is { } dd ? $"Ngày {dd:dd} tháng {dd:MM} năm {dd:yyyy}" : "Ngày ... tháng ... năm ...");
        dp.Format.Alignment = ParagraphAlignment.Center;
        dp.Format.Font.Italic = true;
        if (tt.Element("TTHDLQuan") is { } rel)
        {
            var tch = V(rel, "TCHDon");
            var kind = tch is "1" or "3" ? "Thay thế cho" : "Điều chỉnh cho";
            string Day(string? s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d0)
                ? d0.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) : s ?? "";
            // TCHDon 3 / 4 (QĐ 1233/QĐ-CT): thay thế / điều chỉnh cho nhiều hoá đơn theo bảng kê 01/BK-ĐCTT (SBKCLQuan, NBKCLQuan).
            var rp = sec.AddParagraph(tch is "3" or "4"
                ? $"({kind} các hoá đơn theo bảng kê 01/BK-ĐCTT số {V(rel, "SBKCLQuan")} ngày {Day(V(rel, "NBKCLQuan"))})"
                : $"({kind} hoá đơn mẫu số {V(rel, "KHMSHDCLQuan")}, ký hiệu {V(rel, "KHHDCLQuan")}, số {V(rel, "SHDCLQuan")}, ngày {Day(V(rel, "NLHDCLQuan"))})");
            rp.Format.Alignment = ParagraphAlignment.Center;
            rp.Format.Font.Bold = true;
            rp.Format.Font.Size = 9;
        }
        if (!string.IsNullOrWhiteSpace(meta.TaxAuthCode))
        {
            var cq = sec.AddParagraph($"Mã của cơ quan thuế: {meta.TaxAuthCode}");
            cq.Format.Alignment = ParagraphAlignment.Center;
            cq.Format.Font.Size = 8.5;
        }

        // --- Người mua
        var bp = sec.AddParagraph();
        bp.Format.SpaceBefore = Unit.FromPoint(10);
        bp.Format.Borders.Top.Width = 0.5;
        bp.Format.Borders.Top.Color = Line;
        bp.Format.Borders.DistanceFromTop = Unit.FromPoint(6);
        Info(sec, "Họ tên người mua hàng", V(buyer, "HVTNMHang"));
        Info(sec, "Tên đơn vị", V(buyer, "Ten"), bold: true);
        Info(sec, "Mã số thuế", V(buyer, "MST"));
        Info(sec, "Địa chỉ", V(buyer, "DChi"));
        Info(sec, "Hình thức thanh toán", V(tt, "HTTToan") + (currency is "" or "VND" ? "" : $"   ·   Đơn vị tiền tệ: {currency} (tỷ giá {V(tt, "TGia")})"));

        // --- Hàng hoá, dịch vụ
        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);
        var cols = vat
            ? new (string t, double w, ParagraphAlignment a)[] { ("STT", 26, ParagraphAlignment.Center), ("Tên hàng hoá, dịch vụ", 0, ParagraphAlignment.Left), ("ĐVT", 40, ParagraphAlignment.Center), ("Số lượng", 50, ParagraphAlignment.Right), ("Đơn giá", 66, ParagraphAlignment.Right), ("Chiết khấu", 58, ParagraphAlignment.Right), ("Thuế suất", 42, ParagraphAlignment.Center), ("Thành tiền chưa thuế", 78, ParagraphAlignment.Right) }
            : new (string t, double w, ParagraphAlignment a)[] { ("STT", 26, ParagraphAlignment.Center), ("Tên hàng hoá, dịch vụ", 0, ParagraphAlignment.Left), ("ĐVT", 44, ParagraphAlignment.Center), ("Số lượng", 56, ParagraphAlignment.Right), ("Đơn giá", 72, ParagraphAlignment.Right), ("Chiết khấu", 62, ParagraphAlignment.Right), ("Thành tiền", 86, ParagraphAlignment.Right) };
        var fixedW = cols.Sum(c => c.w);
        var t = sec.AddTable();
        t.Borders.Width = 0.4;
        t.Borders.Color = Line;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(2);
        t.Format.Font.Size = 8.5;
        foreach (var c in cols)
            t.AddColumn(Unit.FromPoint(c.w == 0 ? width - fixedW : c.w)).Format.Alignment = c.a;
        var hr = t.AddRow();
        hr.HeadingFormat = true;
        hr.Shading.Color = HeadBg;
        hr.Format.Font.Bold = true;
        hr.VerticalAlignment = VerticalAlignment.Center;
        for (var i = 0; i < cols.Length; i++)
        {
            hr.Cells[i].AddParagraph(cols[i].t);
            hr.Cells[i].Format.Alignment = ParagraphAlignment.Center;
        }
        foreach (var it in nd.Element("DSHHDVu")?.Elements("HHDVu") ?? [])
        {
            var r = t.AddRow();
            var k = 0;
            r.Cells[k++].AddParagraph(V(it, "STT"));
            var name = r.Cells[k++].AddParagraph(V(it, "THHDVu"));
            if (V(it, "MHHDVu") is { Length: > 0 } code) name.AddFormattedText($"  ({code})", new Font { Color = Muted, Size = 7.5 });
            r.Cells[k++].AddParagraph(V(it, "DVTinh"));
            r.Cells[k++].AddParagraph(Pdf.Money(D(it, "SLuong"), 3));
            r.Cells[k++].AddParagraph(Pdf.Money(D(it, "DGia"), 2));
            var ck = D(it, "STCKhau");
            r.Cells[k++].AddParagraph(ck == 0 ? "" : Pdf.Money(ck, md));
            if (vat) r.Cells[k++].AddParagraph(V(it, "TSuat"));
            r.Cells[k].AddParagraph(Pdf.Money(D(it, "ThTien"), md));
        }

        // --- Tổng hợp
        var sumT = sec.AddTable();
        sumT.Format.Font.Size = 9;
        sumT.TopPadding = sumT.BottomPadding = Unit.FromPoint(1.5);
        sumT.AddColumn(Unit.FromPoint(width - 120));
        sumT.AddColumn(Unit.FromPoint(120)).Format.Alignment = ParagraphAlignment.Right;
        void Sum(string label, decimal v, bool bold = false)
        {
            var r = sumT.AddRow();
            r.Cells[0].AddParagraph(label).Format.Alignment = ParagraphAlignment.Right;
            r.Cells[1].AddParagraph(Pdf.Money(v, md));
            if (bold) r.Format.Font.Bold = true;
        }
        sumT.AddRow().Height = Unit.FromPoint(4);
        if (vat)
            foreach (var g in pay.Element("THTTLTSuat")?.Elements("LTSuat") ?? [])
            {
                var rate = V(g, "TSuat");
                var label = rate switch { "KCT" => "không chịu thuế", "KKKNT" => "không kê khai, nộp thuế", _ => rate };
                Sum($"Tiền hàng chịu thuế suất {label}: {Pdf.Money(D(g, "ThTien"), md)}   ·   Tiền thuế", D(g, "TThue"));
            }
        Sum("Cộng tiền hàng (chưa thuế)", D(pay, "TgTCThue"));
        if (vat) Sum("Tiền thuế GTGT", D(pay, "TgTThue"));
        Sum("Tổng tiền thanh toán", D(pay, "TgTTTBSo"), bold: true);
        var words = sec.AddParagraph();
        words.Format.SpaceBefore = Unit.FromPoint(4);
        words.AddText("Số tiền viết bằng chữ: ");
        words.AddFormattedText(V(pay, "TgTTTBChu"), new Font { Italic = true, Bold = true });
        if (V(data, "GChu") is { Length: > 0 } note) Info(sec, "Ghi chú", note);

        // --- Chữ ký
        var sig = sec.AddTable();
        sig.Format.Alignment = ParagraphAlignment.Center;
        sig.AddColumn(Unit.FromPoint(width / 2));
        sig.AddColumn(Unit.FromPoint(width / 2));
        var sr = sig.AddRow();
        sr.TopPadding = Unit.FromPoint(16);
        foreach (var (cell, who) in new[] { (sr.Cells[0], "Người mua hàng"), (sr.Cells[1], "Người bán hàng") })
        {
            cell.AddParagraph(who).Format.Font.Bold = true;
            var hint = cell.AddParagraph(who == "Người bán hàng" ? "(Ký điện tử)" : "(Ký, ghi rõ họ tên)");
            hint.Format.Font.Italic = true;
            hint.Format.Font.Color = Muted;
            hint.Format.Font.Size = 8;
        }
        var ss = sig.AddRow();
        ss.TopPadding = Unit.FromPoint(10);
        var issued = meta.Status is "issued" or "accepted" or "sent";
        var stamp = ss.Cells[1].AddParagraph();
        if (issued)
        {
            stamp.AddText($"Phát hành bởi: {V(seller, "Ten")}");
            if (date is { } d2)
            {
                stamp.AddLineBreak();
                stamp.AddText($"Ngày: {d2.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");
            }
            stamp.AddLineBreak();
            stamp.AddText("(Chưa gắn chữ ký số trong bản dựng khung)");
            stamp.Format.Borders.Width = 0.6;
            stamp.Format.Borders.Color = new Color(47, 125, 50);
            stamp.Format.Borders.Distance = Unit.FromPoint(4);
        }
        else stamp.AddText("Chưa phát hành");
        stamp.Format.Font.Size = 8;
        stamp.Format.Font.Color = issued ? new Color(47, 125, 50) : Muted;

        if (meta.Status == "cancelled" && !string.IsNullOrWhiteSpace(meta.CancelReason))
        {
            var cp = sec.AddParagraph($"Hoá đơn đã huỷ. Lý do: {meta.CancelReason}");
            cp.Format.SpaceBefore = Unit.FromPoint(10);
            cp.Format.Font.Color = new Color(180, 35, 24);
            cp.Format.Font.Bold = true;
        }

        // --- Chân trang: tra cứu
        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Font.Color = Muted;
        foot.Format.Alignment = ParagraphAlignment.Center;
        foot.AddText((string.IsNullOrWhiteSpace(meta.LookupCode) ? "" : $"Mã tra cứu: {meta.LookupCode}   ·   ")
                     + $"Nhà cung cấp: {meta.ProviderName ?? "—"}   ·   Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();

        var wm = WatermarkText(meta);
        return Pdf.Render(doc, wm is null ? null : pdf => Pdf.Watermark(pdf, wm));
    }

    /// <summary>
    /// Bản thể hiện phiếu xuất kho điện tử theo bố cục mẫu 03/XKNB / 04/HGĐL Phụ lục III TT 91/2026/TT-BTC: người xuất hàng, lệnh điều động / hợp đồng kinh tế,
    /// người vận chuyển, phương tiện, kho xuất / nhận, người nhận; bảng hàng (mã số, ĐVT, số lượng, đơn giá, thành tiền) — không thuế, không tổng thanh toán.
    /// </summary>
    private static byte[] RenderStock(XElement data, EInvoicePdfMeta meta)
    {
        var tt = data.Element("TTChung")!;
        var nd = data.Element("NDHDon")!;
        var nb = nd.Element("NBan")!;
        var nm = nd.Element("NMua")!;
        string V(XElement? e, string name) => e?.Element(name)?.Value.Trim() ?? "";
        decimal D(XElement? e, string name) => decimal.TryParse(V(e, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;
        string Day(string s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d0)
            ? d0.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) : s;
        var serial = V(tt, "KHHDon");
        var agency = EInvoiceStockRules.IsAgency(serial);
        var no = V(tt, "SHDon");
        var date = DateTime.TryParseExact(V(tt, "NLap"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var nl) ? nl : (DateTime?)null;
        var md = V(tt, "DVTTe") is "" or "VND" ? 0 : 2;
        var doc = Pdf.NewDocument($"Phiếu xuất kho {V(tt, "KHMSHDon")}{serial} số {no}");
        var sec = Pdf.AddPage(doc, false);
        const double width = 595.28 - 2 * 34.02;

        var top = sec.AddTable();
        top.AddColumn(Unit.FromPoint(width * 0.64));
        top.AddColumn(Unit.FromPoint(width * 0.36));
        var tr = top.AddRow();
        var left = tr.Cells[0];
        var form = left.AddParagraph($"Mẫu số: {EInvoiceStockRules.FormCode(serial)}");
        form.Format.Font.Size = 7.5;
        form.Format.Font.Color = Muted;
        Info(left, agency ? "Tên tổ chức, cá nhân" : "Tên người xuất hàng", V(nb, "Ten"), bold: true);
        Info(left, "Mã số thuế", V(nb, "MST"));
        if (!agency) Info(left, "Theo lệnh điều động số", V(nb, "LDDNBo"));
        Info(left, "Địa chỉ kho xuất hàng", V(nb, "DChi"));
        var right = tr.Cells[1];
        right.Format.Alignment = ParagraphAlignment.Right;
        Info(right, "Mẫu số", V(tt, "KHMSHDon"));
        Info(right, "Ký hiệu", serial, bold: true);
        var noP = right.AddParagraph();
        noP.AddText("Số: ");
        noP.AddFormattedText(no.Length == 0 ? "(chưa cấp)" : no.PadLeft(8, '0'), new Font { Bold = true, Size = 12, Color = new Color(180, 35, 24) });

        var title = sec.AddParagraph(V(tt, "THDon").ToUpper(CultureInfo.GetCultureInfo("vi-VN")));
        title.Format.Alignment = ParagraphAlignment.Center;
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceBefore = Unit.FromPoint(12);
        var sub = sec.AddParagraph("(Bản thể hiện của phiếu xuất kho điện tử)");
        sub.Format.Alignment = ParagraphAlignment.Center;
        sub.Format.Font.Italic = true;
        sub.Format.Font.Color = Muted;
        var dp = sec.AddParagraph(date is { } dd ? $"Ngày {dd:dd} tháng {dd:MM} năm {dd:yyyy}" : "Ngày ... tháng ... năm ...");
        dp.Format.Alignment = ParagraphAlignment.Center;
        dp.Format.Font.Italic = true;
        if (tt.Element("TTHDLQuan") is { } rel)
        {
            var rp = sec.AddParagraph($"(Thay thế cho phiếu mẫu số {V(rel, "KHMSHDCLQuan")}, ký hiệu {V(rel, "KHHDCLQuan")}, số {V(rel, "SHDCLQuan")}, ngày {Day(V(rel, "NLHDCLQuan"))})");
            rp.Format.Alignment = ParagraphAlignment.Center;
            rp.Format.Font.Bold = true;
            rp.Format.Font.Size = 9;
        }
        if (!string.IsNullOrWhiteSpace(meta.TaxAuthCode))
        {
            var cq = sec.AddParagraph($"Mã của cơ quan thuế: {meta.TaxAuthCode}");
            cq.Format.Alignment = ParagraphAlignment.Center;
            cq.Format.Font.Size = 8.5;
        }
        var bp = sec.AddParagraph();
        bp.Format.SpaceBefore = Unit.FromPoint(8);
        bp.Format.Borders.Top.Width = 0.5;
        bp.Format.Borders.Top.Color = Line;
        if (agency)
        {
            Info(sec, "Căn cứ hợp đồng kinh tế số", $"{V(nb, "HDKTSo")}   ngày {Day(V(nb, "HDKTNgay"))}   với {V(nm, "Ten")}   MST: {V(nm, "MST")}");
            Info(sec, "Họ tên người vận chuyển", V(nb, "TNVChuyen") + (V(nb, "HDSo") is { Length: > 0 } hd ? $"   ·   Hợp đồng số: {hd}" : ""));
            Info(sec, "Phương tiện vận chuyển", V(nb, "PTVChuyen"));
            Info(sec, "Xuất tại kho", V(nb, "DChi"));
            Info(sec, "Nhập tại kho", V(nm, "DChi"));
        }
        else
        {
            if (V(nb, "TNVChuyen") is { Length: > 0 } carrier) Info(sec, "Tên người vận chuyển", carrier);
            Info(sec, "Phương tiện vận chuyển", V(nb, "PTVChuyen"));
            if (V(nb, "HDSo") is { Length: > 0 } hd) Info(sec, "Hợp đồng vận chuyển số", hd);
            Info(sec, "Tên người nhận hàng", V(nm, "Ten") + (V(nm, "HVTNNHang") is { Length: > 0 } c ? $" ({c})" : ""), bold: true);
            Info(sec, "Địa điểm nhận hàng", V(nm, "DChi"));
            Info(sec, "Mã số thuế", V(nm, "MST"));
        }

        sec.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);
        var items = (nd.Element("DSHHDVu")?.Elements("HHDVu") ?? []).ToList();
        var price = items.Any(i => i.Element("DGia") is not null);
        var cols = new List<(string t, double w, ParagraphAlignment a)>
        {
            ("STT", 26, ParagraphAlignment.Center), ("Tên nhãn hiệu, quy cách, phẩm chất vật tư (sản phẩm, hàng hoá)", 0, ParagraphAlignment.Left),
            ("Mã số", 64, ParagraphAlignment.Left), ("Đơn vị tính", 50, ParagraphAlignment.Center), ("Số lượng", 60, ParagraphAlignment.Right),
        };
        if (price) cols.AddRange([("Đơn giá", 70, ParagraphAlignment.Right), ("Thành tiền", 84, ParagraphAlignment.Right)]);
        var fixedW = cols.Sum(c => c.w);
        var t = sec.AddTable();
        t.Borders.Width = 0.4;
        t.Borders.Color = Line;
        t.LeftPadding = t.RightPadding = Unit.FromPoint(3);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(2);
        t.Format.Font.Size = 8.5;
        foreach (var c in cols) t.AddColumn(Unit.FromPoint(c.w == 0 ? width - fixedW : c.w)).Format.Alignment = c.a;
        var hr = t.AddRow();
        hr.HeadingFormat = true;
        hr.Shading.Color = HeadBg;
        hr.Format.Font.Bold = true;
        for (var i = 0; i < cols.Count; i++)
        {
            hr.Cells[i].AddParagraph(cols[i].t);
            hr.Cells[i].Format.Alignment = ParagraphAlignment.Center;
        }
        decimal total = 0;
        foreach (var it in items)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph(V(it, "STT"));
            r.Cells[1].AddParagraph(V(it, "THHDVu"));
            r.Cells[2].AddParagraph(V(it, "MHHDVu"));
            r.Cells[3].AddParagraph(V(it, "DVTinh"));
            r.Cells[4].AddParagraph(Pdf.Money(D(it, "SLuong"), 3));
            if (price)
            {
                r.Cells[5].AddParagraph(Pdf.Money(D(it, "DGia"), 2));
                r.Cells[6].AddParagraph(Pdf.Money(D(it, "ThTien"), md));
                total += D(it, "ThTien");
            }
        }
        if (price)
        {
            var tr2 = t.AddRow();
            tr2.Format.Font.Bold = true;
            tr2.Cells[0].MergeRight = cols.Count - 2;
            tr2.Cells[0].AddParagraph("Tổng cộng").Format.Alignment = ParagraphAlignment.Right;
            tr2.Cells[cols.Count - 1].AddParagraph(Pdf.Money(total, md));
        }
        if (V(data, "GChu") is { Length: > 0 } note) Info(sec, "Ghi chú", note);

        var sig = sec.AddTable();
        sig.Format.Alignment = ParagraphAlignment.Center;
        sig.AddColumn(Unit.FromPoint(width / 2));
        sig.AddColumn(Unit.FromPoint(width / 2));
        var sr = sig.AddRow();
        sr.TopPadding = Unit.FromPoint(16);
        sr.Cells[0].AddParagraph("Người nhận hàng").Format.Font.Bold = true;
        sr.Cells[1].AddParagraph("Thủ trưởng đơn vị").Format.Font.Bold = true;
        var h1 = sr.Cells[0].AddParagraph("(Ký, ghi rõ họ tên)");
        var h2 = sr.Cells[1].AddParagraph("(Chữ ký số)");
        foreach (var h in new[] { h1, h2 })
        {
            h.Format.Font.Italic = true;
            h.Format.Font.Color = Muted;
            h.Format.Font.Size = 8;
        }
        var ss = sig.AddRow();
        ss.TopPadding = Unit.FromPoint(10);
        var issued = meta.Status is "issued" or "accepted" or "sent";
        var stamp = ss.Cells[1].AddParagraph(issued ? $"Phát hành bởi: {V(nb, "Ten")}" : "Chưa phát hành");
        if (issued && date is { } d2)
        {
            stamp.AddLineBreak();
            stamp.AddText($"Ngày: {d2.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");
        }
        stamp.Format.Font.Size = 8;
        stamp.Format.Font.Color = issued ? new Color(47, 125, 50) : Muted;

        var foot = sec.Footers.Primary.AddParagraph();
        foot.Format.Font.Size = 7.5;
        foot.Format.Font.Color = Muted;
        foot.Format.Alignment = ParagraphAlignment.Center;
        foot.AddText((string.IsNullOrWhiteSpace(meta.LookupCode) ? "" : $"Mã tra cứu: {meta.LookupCode}   ·   ") + $"Nhà cung cấp: {meta.ProviderName ?? "—"}   ·   Trang ");
        foot.AddPageField();
        foot.AddText("/");
        foot.AddNumPagesField();
        var wm = WatermarkText(meta);
        return Pdf.Render(doc, wm is null ? null : pdf => Pdf.Watermark(pdf, wm));
    }

    private static void Info(Cell cell, string label, string value, bool bold = false) => Line1(cell.AddParagraph(), label, value, bold);
    private static void Info(Section sec, string label, string value, bool bold = false) => Line1(sec.AddParagraph(), label, value, bold);

    private static void Line1(Paragraph p, string label, string value, bool bold)
    {
        p.Format.SpaceBefore = Unit.FromPoint(1.5);
        p.AddFormattedText(label + ": ", new Font { Color = Muted });
        if (bold) p.AddFormattedText(value, TextFormat.Bold);
        else p.AddText(value);
    }
}
