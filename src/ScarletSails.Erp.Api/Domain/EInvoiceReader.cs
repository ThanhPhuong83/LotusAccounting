using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đọc tệp XML hoá đơn điện tử (định dạng chuẩn của cơ quan thuế: HDon / DLHDon / TTChung, NDHDon / NBan, NMua, DSHHDVu / HHDVu, TToan)
/// để lập hoá đơn mua. Dòng TChat 1 = hàng hoá, dịch vụ; 2 = khuyến mại (không tính tiền, bỏ qua); 3 = chiết khấu thương mại (trừ vào các dòng
/// hàng cùng thuế suất theo tỷ lệ); 4 = ghi chú (bỏ qua).
/// </summary>
public static class EInvoiceReader
{
    public sealed record Line(int Stt, string? Code, string Name, string? Unit, decimal Quantity, decimal UnitPrice, decimal Discount, decimal Amount,
        decimal? VatRate, string RateLabel);

    public sealed record Invoice(string? TemplateCode, string? Series, string? Number, DateTime? Date, string Currency, decimal ExchangeRate,
        string? PaymentMethod, string SellerName, string? SellerTaxCode, string? SellerAddress, string? BuyerName, string? BuyerTaxCode,
        List<Line> Lines, decimal TotalNet, decimal TotalVat, decimal TotalPayment, string? AuthorityCode, List<string> Warnings);

    private static string V(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));

    private static XElement? El(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static string? Txt(XElement? parent, string name) => El(parent, name)?.Value.Trim() is { Length: > 0 } s ? s : null;

    private static decimal Num(XElement? parent, string name)
        => decimal.TryParse(Txt(parent, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>"10%" → 10; "KCT" / "KKKNT" / trống → null (không thuế GTGT); "KHAC:3,5%" → 3,5.</summary>
    public static decimal? Rate(string? label)
    {
        var s = (label ?? "").Trim().ToUpperInvariant().Replace("KHAC:", "").Replace(",", ".").TrimEnd('%');
        if (s.Length == 0 || s is "KCT" or "KKKNT" or "KHAC") return null;
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static Invoice Parse(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml, LoadOptions.None);
        }
        catch (XmlException)
        {
            throw new ErpException("Tệp không phải XML hợp lệ.");
        }
        var root = doc.Root!;
        var dl = root.Name.LocalName == "DLHDon" ? root : root.Descendants().FirstOrDefault(e => e.Name.LocalName == "DLHDon")
            ?? throw new ErpException("Không phải tệp XML hoá đơn điện tử (không thấy DLHDon).");
        var tt = El(dl, "TTChung");
        var nd = El(dl, "NDHDon") ?? throw new ErpException("Tệp XML thiếu nội dung hoá đơn (NDHDon).");
        var nban = El(nd, "NBan");
        var nmua = El(nd, "NMua");
        var warnings = new List<string>();
        DateTime? date = DateTime.TryParse(Txt(tt, "NLap"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;
        var currency = (Txt(tt, "DVTTe") ?? "VND").ToUpperInvariant();
        var rate = Num(tt, "TGia");
        if (rate <= 0) rate = 1;

        var raw = (El(nd, "DSHHDVu")?.Elements().Where(e => e.Name.LocalName == "HHDVu") ?? []).Select(h => new
        {
            Kind = (int)Num(h, "TChat") is var k && k > 0 ? k : 1,
            Stt = (int)Num(h, "STT"),
            Code = Txt(h, "MHHDVu"),
            Name = Txt(h, "THHDVu") ?? "",
            Unit = Txt(h, "DVTinh"),
            Qty = Num(h, "SLuong"),
            Price = Num(h, "DGia"),
            Disc = Num(h, "STCKhau"),
            Amount = Num(h, "ThTien"),
            Label = Txt(h, "TSuat") ?? "",
        }).ToList();
        if (raw.Count == 0) throw new ErpException("Hoá đơn không có dòng hàng hoá, dịch vụ.");
        var goods = raw.Where(r => r.Kind == 1).ToList();
        if (goods.Count == 0) throw new ErpException("Hoá đơn không có dòng hàng hoá, dịch vụ tính tiền.");
        if (raw.Any(r => r.Kind == 2)) warnings.Add("Có dòng hàng khuyến mại (không thu tiền) — không đưa vào hoá đơn mua; nhập kho hàng khuyến mại bằng phiếu nhập riêng nếu cần.");

        // Chiết khấu thương mại (TChat 3): trừ vào các dòng hàng cùng thuế suất theo tỷ lệ thành tiền.
        var extra = goods.ToDictionary(g => g, _ => 0m);
        foreach (var ck in raw.Where(r => r.Kind == 3).GroupBy(r => Rate(r.Label)))
        {
            var pool = goods.Where(g => Rate(g.Label) == ck.Key).ToList();
            var total = ck.Sum(r => r.Amount);
            var basis = pool.Sum(g => g.Amount);
            if (pool.Count == 0 || basis <= 0) { warnings.Add($"Chiết khấu thương mại {V(total)} không có dòng hàng cùng thuế suất để trừ — kiểm tra lại."); continue; }
            decimal used = 0;
            for (var i = 0; i < pool.Count; i++)
            {
                var part = i == pool.Count - 1 ? total - used : decimal.Round(total * pool[i].Amount / basis, 0, MidpointRounding.AwayFromZero);
                extra[pool[i]] += part;
                used += part;
            }
            warnings.Add($"Đã trừ chiết khấu thương mại {V(total)} vào {pool.Count} dòng hàng cùng thuế suất.");
        }
        var numbered = goods.All(g => g.Stt > 0) && goods.Select(g => g.Stt).Distinct().Count() == goods.Count;   // người bán để trùng / trống số thứ tự: đánh lại
        var lines = goods.Select((g, i) =>
        {
            var qty = g.Qty == 0 ? 1 : g.Qty;
            var price = g.Price == 0 && g.Qty == 0 ? g.Amount + g.Disc : g.Price;
            return new Line(numbered ? g.Stt : i + 1, g.Code, g.Name, g.Unit, qty, price, g.Disc + extra[g], g.Amount - extra[g], Rate(g.Label), g.Label);
        }).ToList();

        var tto = El(nd, "TToan");
        var totalNet = Num(tto, "TgTCThue");
        var totalVat = Num(tto, "TgTThue");
        var totalPay = Num(tto, "TgTTTBSo");
        var sumNet = lines.Sum(l => l.Amount);
        if (totalNet != 0 && Math.Abs(sumNet - totalNet) > 1)
            warnings.Add($"Tổng tiền hàng các dòng {V(sumNet)} khác tổng chưa thuế trên hoá đơn {V(totalNet)}.");
        if (totalNet == 0) totalNet = sumNet;
        if (totalPay == 0) totalPay = totalNet + totalVat;
        var authority = Txt(root, "MCCQT");
        if (string.IsNullOrEmpty(authority) && root.Name.LocalName == "HDon")
            warnings.Add("Hoá đơn chưa có mã của cơ quan thuế (MCCQT) — kiểm tra hoá đơn có mã hay không mã trước khi kê khai.");
        if (string.IsNullOrEmpty(Txt(nban, "MST"))) warnings.Add("Hoá đơn không có mã số thuế người bán.");
        return new(Txt(tt, "KHMSHDon"), Txt(tt, "KHHDon"), Txt(tt, "SHDon"), date, currency, rate, Txt(tt, "HTTToan"),
            Txt(nban, "Ten") ?? "(không tên)", Txt(nban, "MST"), Txt(nban, "DChi"), Txt(nmua, "Ten"), Txt(nmua, "MST"),
            lines, totalNet, totalVat, totalPay, authority, warnings);
    }

    /// <summary>Dịch vụ hay hàng hoá (gợi ý khi chưa có mặt hàng): tên / đơn vị tính kiểu dịch vụ, phí, cước, thuê.</summary>
    public static bool LooksLikeService(Line l)
    {
        var t = $" {BankRecon.Norm(l.Name)} {BankRecon.Norm(l.Unit)} ";
        string[] keys = [" dich vu ", " phi ", " cuoc ", " thue ", " van chuyen ", " sua chua ", " bao tri ", " tu van ", " quang cao ", " lan ", " thang ", " goi ",
            " dien ", " nuoc ", " internet ", " phan mem ", " ban quyen "];
        return keys.Any(k => t.Contains(k, StringComparison.Ordinal));
    }
}
