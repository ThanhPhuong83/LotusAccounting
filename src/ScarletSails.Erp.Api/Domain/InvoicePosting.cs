using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text.RegularExpressions;
using System.Xml;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="State">none: tệp không có chữ ký; valid: chữ ký khớp nội dung, chứng thư của đúng người bán; other: chữ ký khớp nhưng chứng thư không ghi mã số thuế người bán;
/// invalid: nội dung đã bị sửa sau khi ký.</param>
public sealed record SignatureCheck(string State, string Text);

/// <summary>
/// Kiểm chữ ký số của người bán trên tệp XML hoá đơn: nội dung hoá đơn (DLHDon) có đúng như lúc ký không, chứng thư có ghi mã số thuế người bán không.
/// Chưa kiểm chứng thư do tổ chức nào cấp, còn hiệu lực hay đã thu hồi (cần danh sách tổ chức chứng thực).
/// </summary>
public static class InvoiceSignature
{
    public static SignatureCheck Check(string xml, string? sellerTax)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        try
        {
            using var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc.Load(r);
        }
        catch (XmlException) { return new("none", "Không đọc được tệp để kiểm chữ ký số."); }
        var data = doc.SelectSingleNode("//*[local-name()='DLHDon']") as XmlElement;
        var id = data is null ? null : new[] { "Id", "ID", "id" }.Select(data.GetAttribute).FirstOrDefault(x => x != "");
        var sigs = doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).OfType<XmlElement>().Take(10).ToList();
        if (sigs.Count == 0) return new("none", "Tệp không có chữ ký số.");
        // Nhiều chữ ký (người bán, cơ quan thuế cấp mã): xét chữ ký trùm lên nội dung hoá đơn và chứng thư ghi mã số thuế người bán trước.
        SignatureCheck? best = null;
        foreach (var s in sigs)
        {
            var c = One(doc, s, id, sellerTax);
            if (c is null) continue;
            if (c.State is "valid" or "invalid") return c;
            best ??= c;
        }
        return best ?? new("none", "Không có chữ ký nào trùm lên nội dung hoá đơn.");
    }

    private static SignatureCheck? One(XmlDocument doc, XmlElement sig, string? dataId, string? sellerTax)
    {
        try
        {
            var sx = new SignedXml(doc);
            sx.LoadXml(sig);
            var cert = sx.KeyInfo.OfType<KeyInfoX509Data>().SelectMany(k => k.Certificates?.Cast<X509Certificate2>() ?? []).FirstOrDefault();
            var covers = sx.SignedInfo?.References.Cast<Reference>().Any(x => string.IsNullOrEmpty(x.Uri) || (dataId is not null && x.Uri == "#" + dataId)) == true;
            if (!covers) return null;
            var mine = cert is not null && SubjectHasTax(cert.Subject, sellerTax);
            if (!(cert is null ? sx.CheckSignature() : sx.CheckSignature(cert, true)))
                return new("invalid", "Chữ ký số không khớp nội dung: hoá đơn đã bị sửa sau khi ký.");
            var who = cert is null ? "không kèm chứng thư" : Name(cert.Subject);
            return mine ? new("valid", $"Chữ ký số khớp nội dung, người ký: {who}.") : new("other", $"Chữ ký số khớp nội dung nhưng chứng thư không ghi mã số thuế người bán (người ký: {who}).");
        }
        catch (CryptographicException) { return new("none", "Không kiểm được chữ ký số (thuật toán hoặc chứng thư không hỗ trợ)."); }
    }

    /// <summary>Mã số thuế trong tên chủ thể chứng thư ("MST:0101234567"), so nguyên mã, không so một phần.</summary>
    public static bool SubjectHasTax(string subject, string? tax)
    {
        var t = (tax ?? "").Replace(" ", "");
        return t.Length >= 10 && Regex.Matches(subject, @"\d[\d\-]{9,}").Any(m => m.Value.TrimEnd('-') == t);
    }

    private static string Name(string subject) => Regex.Match(subject, @"(?:^|,\s*)CN=(""[^""]+""|[^,]+)") is { Success: true } m ? m.Groups[1].Value.Trim('"', ' ') : subject;
}

/// <summary>Quy tắc của agent Kiểm tra, hạch toán hoá đơn mua (253).</summary>
public static partial class InvoicePostRules
{
    /// <summary>Cấu hình agent.</summary>
    public sealed class Config
    {
        /// <summary>Chỉ xét hoá đơn từ ngày này; trống = đầu tháng hiện tại.</summary>
        public DateTime? Since { get; set; }
        public int? WarehouseId { get; set; }
        /// <summary>Nhà cung cấp chưa có: ask = hỏi người; create = tự thêm vào danh mục khi lập nháp.</summary>
        public string NewSupplier { get; set; } = "ask";
        public bool UseAi { get; set; }
        /// <summary>Mức tự ghi sổ: tổng thanh toán tối đa.</summary>
        public decimal MaxAmount { get; set; } = 5_000_000;
        /// <summary>Mức tự ghi sổ: số hoá đơn mua đã ghi sổ của người bán tối thiểu.</summary>
        public int MinHistory { get; set; } = 3;
        /// <summary>Mức tự ghi sổ: hàng hoá phải khớp đơn mua đang mở.</summary>
        public bool RequireOrder { get; set; } = true;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>
    /// Tên dịch vụ bỏ số và chữ chỉ kỳ: "Tiền điện tháng 3/2026" và "Tiền điện tháng 4/2026" cùng khoá. Chỉ dùng cho dịch vụ — với hàng hoá, số trong tên là quy cách.
    /// </summary>
    public static string ServiceKey(string? name)
        => Regex.Replace(Regex.Replace(Digits().Replace(InvoiceItemMatch.Key(name), " "), @"\b(thang|nam|ky|quy|tu ngay|den ngay|ngay)\b", " "), @"\s+", " ").Trim();

    /// <summary>
    /// Đơn vị tính trên hoá đơn so với mặt hàng: (null, 1) = cùng đơn vị kho hoặc hoá đơn không ghi; (đơn vị, hệ số) = đơn vị quy đổi đã khai; (đơn vị, null) = chưa khai hệ số, phải hỏi người dùng.
    /// </summary>
    public static (string? Unit, decimal? Factor) UnitOf(string? invoiceUnit, string? itemUnit, IReadOnlyDictionary<string, decimal>? units)
    {
        static string N(string? s) => (s ?? "").Trim().TrimEnd('.').Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();
        if (N(invoiceUnit) == "" || N(itemUnit) == "" || N(invoiceUnit) == N(itemUnit) || BankRecon.Norm(invoiceUnit) == BankRecon.Norm(itemUnit)) return (null, 1);
        foreach (var (u, f) in units ?? new Dictionary<string, decimal>())
            if (N(u) == N(invoiceUnit)) return (u, f);
        return (invoiceUnit!.Trim(), null);
    }

    public static string UnitText(int stt, string unit, string? itemUnit) => $"Dòng {stt}: hoá đơn tính theo {unit}, kho tính theo {itemUnit}, chưa khai 1 {unit} bằng bao nhiêu {itemUnit}.";

    /// <summary>Ký hiệu hoá đơn: "C26TAA" / "1C26TAA" — chữ C: có mã của cơ quan thuế, K: không mã.</summary>
    public static bool NeedsAuthorityCode(string? series) => Regex.IsMatch((series ?? "").Trim().ToUpperInvariant(), @"^\d?C\d{2}");

    /// <summary>Hoá đơn thay thế / điều chỉnh: có thông tin hoá đơn liên quan (TTHDLQuan) trong tệp.</summary>
    public static bool IsCorrection(string xml) => Regex.IsMatch(xml, @"<(?:\w+:)?TTHDLQuan(?:\s[^>]*)?(?<!/)>");

    /// <param name="Blocks">Lý do không được lập chứng từ.</param>
    /// <param name="Warnings">Cần người xem, vẫn lập nháp được.</param>
    public sealed record Checks(List<string> Blocks, List<string> Warnings);

    public static Checks Check(EInvoiceReader.Invoice inv, string xml, SignatureCheck sign, string? companyTax, string? risk, bool periodLocked, DateTime today)
    {
        List<string> blocks = [], warns = [];
        if (InvoiceMailRules.NotOurs(companyTax, inv.BuyerTaxCode, inv.SellerTaxCode) is { } why) blocks.Add(Upper(why) + ".");
        if (sign.State == "invalid") blocks.Add(sign.Text);
        else if (sign.State != "valid") warns.Add(sign.Text);
        if (risk is not null) blocks.Add($"Người bán thuộc danh sách rủi ro: {risk}.");
        if (IsCorrection(xml)) blocks.Add("Hoá đơn thay thế hoặc điều chỉnh: đối chiếu với hoá đơn gốc rồi xử lý tay.");
        if (inv.Date is not { } d) blocks.Add("Hoá đơn không có ngày lập.");
        else
        {
            if (d.Date > today) blocks.Add($"Ngày hoá đơn {d:dd'/'MM'/'yyyy} sau ngày hôm nay.");
            if (periodLocked) blocks.Add($"Kỳ {d:MM'/'yyyy} đã khoá sổ.");
        }
        if (inv.Lines.Count == 0) blocks.Add("Hoá đơn không có dòng hàng.");
        if (inv.Lines.Any(l => l.Amount < 0 || l.Quantity <= 0)) blocks.Add("Hoá đơn có dòng số lượng hoặc tiền âm, bằng 0: xử lý tay.");
        if (inv.Lines.FirstOrDefault(l => l.VatRate is { } r && !VoucherRules.VatRates.Contains(r)) is { } odd) blocks.Add($"Dòng {odd.Stt}: thuế suất {odd.RateLabel} không có trong phần mềm.");
        if (NeedsAuthorityCode(inv.Series) && string.IsNullOrWhiteSpace(inv.AuthorityCode)) warns.Add("Ký hiệu là hoá đơn có mã nhưng tệp không có mã của cơ quan thuế.");
        var net = inv.Lines.Sum(l => l.Amount);
        if (Math.Abs(net - inv.TotalNet) > inv.Lines.Count) warns.Add($"Cộng các dòng {V(net)} khác tổng tiền hàng {V(inv.TotalNet)} (chiết khấu cả hoá đơn?).");
        if (Math.Abs(inv.TotalNet + inv.TotalVat - inv.TotalPayment) > 1) warns.Add($"Tiền hàng cộng thuế {V(inv.TotalNet + inv.TotalVat)} khác tổng thanh toán {V(inv.TotalPayment)}.");
        if (Math.Abs(BookedVat(inv) - inv.TotalVat) > inv.Lines.Count) warns.Add($"Thuế tính theo thuế suất từng dòng {V(BookedVat(inv))} khác tiền thuế trên hoá đơn {V(inv.TotalVat)}.");
        if (inv.Currency != "VND") warns.Add($"Hoá đơn {inv.Currency}, tỷ giá trên hoá đơn {inv.ExchangeRate:0.##}: kiểm tra tỷ giá ghi sổ.");
        return new(blocks, warns);
    }

    /// <summary>Đơn giá ghi trên chứng từ: theo hoá đơn; số lượng × đơn giá − chiết khấu lệch thành tiền (làm tròn của người bán) thì lấy (thành tiền + chiết khấu) / số lượng.</summary>
    public static decimal BookPrice(EInvoiceReader.Line l)
        => Math.Abs(l.Quantity * l.UnitPrice - l.Discount - l.Amount) > 1 ? decimal.Round((l.Amount + l.Discount) / l.Quantity, 2) : l.UnitPrice;

    private static decimal BookNet(EInvoiceReader.Line l, int decimals) => TradeRules.Money(l.Quantity * BookPrice(l), decimals) - TradeRules.Money(l.Discount, decimals);

    /// <summary>Tiền thuế, tổng tiền chứng từ sẽ ghi: tính lại từng dòng như lúc lập hoá đơn mua (dòng hoá đơn số lượng ≤ 0 đã bị chặn trước).</summary>
    public static decimal BookedVat(EInvoiceReader.Invoice inv)
        => inv.Lines.Where(l => l.Quantity > 0).Sum(l => TradeRules.Money(BookNet(l, Dec(inv)) * (l.VatRate ?? 0) / 100, Dec(inv)));

    public static decimal BookedTotal(EInvoiceReader.Invoice inv) => inv.Lines.Where(l => l.Quantity > 0).Sum(l => BookNet(l, Dec(inv))) + BookedVat(inv);

    private static int Dec(EInvoiceReader.Invoice inv) => inv.Currency == "VND" ? 0 : 2;

    /// <summary>Đủ điều kiện tự ghi sổ không: null = đủ; chuỗi = lý do chỉ lập nháp.</summary>
    public static string? WhyNotAuto(Config c, decimal totalVnd, int warnings, bool newSupplier, int history, bool goods, bool goodsMatchOrder, bool sureItems)
        => warnings > 0 ? "có điểm cần xem" : newSupplier ? "nhà cung cấp mới" : !sureItems ? "có dòng ghép theo tên hàng" : history < c.MinHistory ? $"người bán mới có {history} hoá đơn đã ghi sổ (cần {c.MinHistory})"
            : totalVnd > c.MaxAmount ? $"tổng tiền vượt mức {V(c.MaxAmount)}" : c.RequireOrder && goods && !goodsMatchOrder ? "hàng hoá chưa khớp đơn mua" : null;

    private static string Upper(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string V(decimal v) => v.ToString("#,0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
}
