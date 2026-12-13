using System.Globalization;
using System.Xml.Linq;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một dòng hàng hoá, dịch vụ trên bảng kê (thành tiền chưa thuế, thuế GTGT, tổng tiền = thành tiền + thuế).</summary>
public sealed record ListLine(string? Code, string Name, string? Unit, decimal Quantity, decimal UnitPrice, decimal Net, decimal? VatRate, decimal Vat)
{
    public decimal Total => Net + Vat;
}

/// <summary>Số hiệu hoá đơn trên bảng kê (ký hiệu mẫu số, ký hiệu, số) — hoá đơn xử lý chưa phát hành thì số trống.</summary>
public sealed record ListInvoiceId(string TemplateCode, string Serial, int? InvoiceNo);

/// <summary>Một dòng bảng kê 01/BK-ĐCTT: thông tin trước (cột 2–12), sau (13–22), chênh lệch (23–26 — Khác để trống).</summary>
public sealed record ListRow(int No, ListInvoiceId Before, ListLine? BeforeLine, ListInvoiceId After, ListLine? AfterLine, string Note)
{
    public decimal DiffNet => (AfterLine?.Net ?? 0) - (BeforeLine?.Net ?? 0);
    public decimal DiffVat => (AfterLine?.Vat ?? 0) - (BeforeLine?.Vat ?? 0);
    public decimal DiffTotal => DiffNet + DiffVat;
}

/// <summary>
/// Bảng kê các hoá đơn điện tử đã lập sai — Mẫu số 01/BK-ĐCTT Phụ lục III Thông tư 91/2026/TT-BTC (khoản 1 Điều 10): một hoá đơn điều chỉnh / thay thế
/// cho nhiều hoá đơn lập sai của cùng một người mua trong cùng tháng, cùng sai thông tin. "(*) Thay thế: thông tin sau điều chỉnh/thay thế là căn cứ lập
/// hoá đơn thay thế; (**) Điều chỉnh: chênh lệch là căn cứ lập hoá đơn điều chỉnh."
/// Số liệu: trước = dòng hàng trên XML hoá đơn lập sai; thay thế — sau = chứng từ của hoá đơn (đã sửa); điều chỉnh — chênh lệch = chứng từ điều chỉnh
/// (HD bổ sung / TL) gắn với từng hoá đơn, sau = trước + chênh lệch. Ghép dòng theo mã hàng, rồi tên, còn lại theo thứ tự.
/// </summary>
public static class ErrorListRules
{
    public const string FormCode = "01/BK-ĐCTT";
    public const string FormName = "Bảng kê các hóa đơn điện tử đã lập sai";
    public const int MaxInvoices = 200;

    /// <summary>Thuế suất từ thẻ TSuat (Phụ lục V QĐ 1233/QĐ-CT): "10%", "KHAC:5.26%" → số; KCT, KKKNT, CTTC… → null (không thuế).</summary>
    public static decimal? ParseRate(string? tsuat)
    {
        if (string.IsNullOrWhiteSpace(tsuat)) return null;
        var t = tsuat.Trim();
        if (t.StartsWith("KHAC:", StringComparison.Ordinal)) t = t[5..];
        return t.EndsWith('%') && decimal.TryParse(t[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var r) ? r : null;
    }

    private static decimal Num(XElement? e) => e is null ? 0 : decimal.Parse(e.Value, NumberStyles.Number, CultureInfo.InvariantCulture);

    /// <summary>
    /// Dòng hàng trên XML hoá đơn đã lập (TChat 1 hàng hoá, 2 khuyến mại, 5 hàng hoá đặc trưng; 3 chiết khấu thương mại mang dấu trừ; bỏ 4 ghi chú).
    /// XML không có thuế từng dòng: tính theo thuế suất, phần lẻ làm tròn dồn vào dòng cuối của mỗi thuế suất để khớp tổng thuế suất (LTSuat) trên hoá đơn.
    /// </summary>
    public static List<ListLine> ParseXmlLines(string xml)
    {
        var x = XDocument.Parse(xml);
        var cur = x.Descendants("DVTTe").FirstOrDefault()?.Value ?? "VND";
        var dec = cur == "VND" ? 0 : 2;
        var lines = new List<(ListLine L, string? Rate)>();
        foreach (var h in x.Descendants("HHDVu"))
        {
            var nature = (int)Num(h.Element("TChat"));
            if (nature == 4) continue;
            var sign = nature == 3 ? -1 : 1;
            var rateText = h.Element("TSuat")?.Value;
            var rate = ParseRate(rateText);
            var net = sign * Num(h.Element("ThTien"));
            var vat = rate is decimal r ? decimal.Round(net * r / 100, dec, MidpointRounding.AwayFromZero) : 0;
            lines.Add((new ListLine(h.Element("MHHDVu")?.Value, h.Element("THHDVu")?.Value ?? "", h.Element("DVTinh")?.Value, Num(h.Element("SLuong")),
                Num(h.Element("DGia")), net, rate, vat), rateText));
        }
        // Khớp tổng thuế theo từng thuế suất trên hoá đơn.
        foreach (var lt in x.Descendants("LTSuat"))
        {
            var rateText = lt.Element("TSuat")?.Value;
            var idx = lines.Select((l, i) => (l, i)).Where(t => t.l.Rate == rateText).Select(t => t.i).ToList();
            if (idx.Count == 0 || lt.Element("TThue") is null) continue;
            var diff = Num(lt.Element("TThue")) - idx.Sum(i => lines[i].L.Vat);
            if (diff != 0) lines[idx[^1]] = (lines[idx[^1]].L with { Vat = lines[idx[^1]].L.Vat + diff }, rateText);
        }
        return lines.Select(t => t.L).ToList();
    }

    public static ListLine FromInvoiceLine(EInvoiceLine l)
        => new(l.Code, l.Name, l.Unit, l.Nature == 3 ? -l.Quantity : l.Quantity, l.UnitPrice, l.SignedNet, l.VatRate, l.SignedVat);

    /// <summary>
    /// Ghép dòng trước / sau: cùng mã hàng (theo thứ tự), rồi cùng tên, còn lại theo thứ tự xuất hiện; dòng thừa đứng riêng.
    /// <paramref name="sameSign"/>: thay thế — chỉ ghép dòng cùng dấu (dòng chiết khấu với dòng chiết khấu); điều chỉnh — chênh lệch có thể âm.
    /// </summary>
    public static List<(ListLine? Before, ListLine? After)> Pair(IReadOnlyList<ListLine> before, IReadOnlyList<ListLine> after, bool sameSign = true)
    {
        bool Sign(ListLine b, ListLine a) => !sameSign || Math.Sign(b.Net) == Math.Sign(a.Net);
        var pairs = new List<(int B, int A)>();
        var usedB = new HashSet<int>();
        var usedA = new HashSet<int>();
        void Match(Func<ListLine, ListLine, bool> eq)
        {
            for (var b = 0; b < before.Count; b++)
            {
                if (usedB.Contains(b)) continue;
                for (var a = 0; a < after.Count; a++)
                {
                    if (usedA.Contains(a) || !eq(before[b], after[a])) continue;
                    pairs.Add((b, a)); usedB.Add(b); usedA.Add(a);
                    break;
                }
            }
        }
        Match((b, a) => !string.IsNullOrWhiteSpace(b.Code) && b.Code == a.Code && Sign(b, a));
        Match((b, a) => string.Equals(b.Name.Trim(), a.Name.Trim(), StringComparison.OrdinalIgnoreCase) && Sign(b, a));
        var restB = Enumerable.Range(0, before.Count).Where(i => !usedB.Contains(i)).ToList();
        var restA = Enumerable.Range(0, after.Count).Where(i => !usedA.Contains(i)).ToList();
        // Thay thế: dòng còn lại cùng dấu ghép theo thứ tự (thay dòng hàng này bằng dòng hàng khác). Điều chỉnh: dòng chênh lệch không khớp là dòng thêm.
        if (sameSign)
            foreach (var sg in new[] { 1, 0, -1 })
            {
                var bs = restB.Where(b => Math.Sign(before[b].Net) == sg).ToList();
                var As = restA.Where(a => Math.Sign(after[a].Net) == sg).ToList();
                for (var k = 0; k < Math.Min(bs.Count, As.Count); k++)
                {
                    pairs.Add((bs[k], As[k])); usedB.Add(bs[k]); usedA.Add(As[k]);
                }
            }
        // Giữ thứ tự dòng của hoá đơn lập sai; dòng mới (không có dòng trước tương ứng) ở cuối.
        var byB = pairs.ToDictionary(p => p.B, p => p.A);
        var result = Enumerable.Range(0, before.Count)
            .Select(b => ((ListLine?)before[b], byB.TryGetValue(b, out var a) ? (ListLine?)after[a] : null)).ToList();
        result.AddRange(Enumerable.Range(0, after.Count).Where(a => !usedA.Contains(a)).Select(a => ((ListLine?)null, (ListLine?)after[a])));
        return result;
    }

    /// <summary>Điều chỉnh: sau = trước + chênh lệch (số lượng, thành tiền, thuế); đơn giá sau = thành tiền / số lượng (số lượng 0 → giữ đơn giá).</summary>
    public static ListLine Apply(ListLine? before, ListLine diff)
    {
        if (before is null) return diff;
        var qty = before.Quantity + diff.Quantity;
        var net = before.Net + diff.Net;
        var price = qty != 0 ? decimal.Round(net / qty, 6, MidpointRounding.AwayFromZero) : before.UnitPrice;
        return before with { Quantity = qty, UnitPrice = price, Net = net, Vat = before.Vat + diff.Vat, VatRate = diff.VatRate ?? before.VatRate };
    }

    private static string N(decimal v) => v.ToString("#,##0.######", CultureInfo.GetCultureInfo("vi-VN"));
    private static string R(decimal? r) => EInvoiceRules.RateLabel(r);

    /// <summary>Ghi chú tự động cho dòng (VD: "Tăng số lượng từ 1 lên 3", "Thay dòng hàng hóa A bằng dòng hàng hóa X").</summary>
    public static string Note(ListLine? b, ListLine? a)
    {
        if (b is null && a is null) return "";
        if (b is null) return $"Thêm dòng hàng hóa {a!.Name}";
        if (a is null) return $"Bỏ dòng hàng hóa {b.Name}";
        var sameItem = (!string.IsNullOrWhiteSpace(b.Code) && b.Code == a.Code) || string.Equals(b.Name.Trim(), a.Name.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!sameItem) return $"Thay dòng hàng hóa {b.Name} bằng dòng hàng hóa {a.Name}";
        var parts = new List<string>();
        if (b.Quantity != a.Quantity) parts.Add($"{(a.Quantity > b.Quantity ? "tăng" : "giảm")} số lượng từ {N(b.Quantity)} {(a.Quantity > b.Quantity ? "lên" : "xuống")} {N(a.Quantity)}");
        if (b.UnitPrice != a.UnitPrice) parts.Add($"{(a.UnitPrice > b.UnitPrice ? "tăng" : "giảm")} đơn giá từ {N(b.UnitPrice)} {(a.UnitPrice > b.UnitPrice ? "lên" : "xuống")} {N(a.UnitPrice)}");
        if (b.VatRate != a.VatRate) parts.Add($"thuế suất từ {R(b.VatRate)} -> {R(a.VatRate)}");
        if (parts.Count == 0 && (b.Net != a.Net || b.Vat != a.Vat)) parts.Add($"thành tiền từ {N(b.Net)} -> {N(a.Net)}");
        if (parts.Count == 0) return "";
        var s = string.Join(", ", parts);
        return char.ToUpper(s[0], CultureInfo.InvariantCulture) + s[1..];
    }

    /// <summary>Các dòng bảng kê của một hoá đơn lập sai: thay thế — so trước / sau; điều chỉnh — chênh lệch từ chứng từ điều chỉnh.</summary>
    public static List<ListRow> Rows(string kind, int startNo, ListInvoiceId before, IReadOnlyList<ListLine> beforeLines, ListInvoiceId after,
        IReadOnlyList<ListLine> afterOrDiff)
    {
        var rows = new List<ListRow>();
        var no = startNo;
        if (kind == "replace")
        {
            foreach (var (b, a) in Pair(beforeLines, afterOrDiff)) rows.Add(new ListRow(no++, before, b, after, a, Note(b, a)));
            return rows;
        }
        // Điều chỉnh: ghép dòng chênh lệch với dòng trước; dòng không điều chỉnh vẫn hiện (sau = trước, chênh lệch 0).
        foreach (var (b, d) in Pair(beforeLines, afterOrDiff, sameSign: false))
        {
            var a = d is null ? b : Apply(b, d);
            rows.Add(new ListRow(no++, before, b, after, a, Note(b, a)));
        }
        return rows;
    }

    /// <summary>Kiểm tra đầu bảng kê và tập hoá đơn (phần không cần CSDL). Trả danh sách lỗi.</summary>
    public static List<string> Validate(string kind, string? listNo, DateTime listDate, string? reason, int reasonCode,
        IReadOnlyList<(string Serial, DateTime IssueDate)> invoices, DateTime today)
    {
        var errs = new List<string>();
        if (kind is not ("adjust" or "replace")) errs.Add("Loại bảng kê phải là điều chỉnh hoặc thay thế.");
        if (string.IsNullOrWhiteSpace(listNo)) errs.Add("Nhập số bảng kê.");
        else if (listNo.Trim().Length > 50) errs.Add("Số bảng kê tối đa 50 ký tự (QĐ 1233/QĐ-CT).");
        if (listDate.Date > today.Date) errs.Add("Ngày bảng kê không được sau hôm nay.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5) errs.Add("Nhập lý do điều chỉnh / thay thế (nội dung sai, tối thiểu 5 ký tự).");
        if (invoices.Count < 2) errs.Add("Chọn từ hai hoá đơn lập sai trở lên (một hoá đơn thì lập điều chỉnh / thay thế trực tiếp).");
        if (invoices.Count > MaxInvoices) errs.Add($"Tối đa {MaxInvoices} hoá đơn một bảng kê.");
        if (invoices.Select(i => (i.IssueDate.Year, i.IssueDate.Month)).Distinct().Count() > 1)
            errs.Add("Các hoá đơn phải lập trong cùng một tháng (khoản 1 Điều 10 Thông tư 91/2026/TT-BTC).");
        if (invoices.Count > 0 && listDate.Date < invoices.Max(i => i.IssueDate).Date) errs.Add("Ngày bảng kê phải từ ngày hoá đơn lập sai muộn nhất.");
        if (kind is "adjust" or "replace")
            foreach (var i in invoices)
                if (EInvoiceAdjustReasons.Error(kind, reasonCode, i.Serial) is { } e) { errs.Add(e); break; }
        return errs;
    }
}
