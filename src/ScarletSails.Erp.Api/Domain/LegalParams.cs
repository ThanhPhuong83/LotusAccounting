using System.Globalization;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Tham số phụ thuộc quy định đang cố định trong phần mềm (205): giá trị đọc thẳng từ hằng số trong mã nguồn — màn "Soát tham số" cho quản trị gắn văn bản làm căn cứ,
/// đặt chu kỳ soát và đánh dấu đã soát. Phần mềm không tự đánh giá văn bản còn hiệu lực hay không: trạng thái văn bản do người dùng cập nhật.
/// ValidUntil = tham số có ngày hết hiệu lực ghi trong phần mềm (vd chính sách giảm thuế GTGT) — quá ngày thì cảnh báo cần cập nhật phiên bản.
/// </summary>
public sealed record LegalParam(string Code, string Area, string Label, string Value, string UsedIn, string? Basis, DateTime? ValidUntil = null);

public static class LegalParams
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
    private static string Rates(IEnumerable<decimal> r) => string.Join("; ", r.Select(x => x.ToString("0.##", Vi) + "%"));

    public static readonly (string Code, string Label)[] Areas =
    [
        ("vat", "Thuế GTGT"), ("tax", "Quản lý thuế"), ("einvoice", "Hoá đơn điện tử"), ("cit", "Thuế TNDN"), ("loan", "Vay / cho vay"), ("cash", "Tiền mặt"), ("other", "Khác"),
    ];

    public static readonly LegalParam[] All =
    [
        new("vat.rates", "vat", "Các thuế suất GTGT được chọn trên chứng từ", Rates(VoucherRules.VatRates), "Chứng từ mua / bán, hoá đơn", null),
        new("vat.reduction", "vat", "Giảm thuế suất GTGT", $"{VatReductionRules.StandardRate.ToString("0.##", Vi)}% → {VatReductionRules.ReducedRate.ToString("0.##", Vi)}%, đến hết {D(VatReductionRules.PolicyEnd)}",
            "Bảng kê giảm thuế GTGT, gợi ý thuế suất", null, VatReductionRules.PolicyEnd),
        new("tax.late_rate", "tax", "Tỷ lệ tính tiền chậm nộp thuế", (TaxDebtRules.LateRatePerDay * 100).ToString("0.###", Vi) + "%/ngày", "Theo dõi nộp thuế (tiền chậm nộp ước tính)", null),
        new("tax.no_auto_allocation_from", "tax", "Tiền nộp thuế chưa ghi kỳ không tự trừ vào khoản đến hạn sớm nhất, từ ngày", D(TaxDebtRules.NoAutoFrom),
            "Nộp thuế & tiền chậm nộp, dự báo dòng tiền", "Điều 14 Luật 108/2025/QH15, Điều 42 Thông tư 89/2026/TT-BTC"),
        new("tax.supplement_years", "tax", "Thời hạn khai bổ sung hồ sơ khai thuế, từ ngày hết hạn nộp hồ sơ", $"{TaxReviewRules.SupplementYears} năm", "Agent Thuế",
            "Khoản 5 Điều 12 Luật 108/2025/QH15, Điều 12 Nghị định 252/2026/NĐ-CP"),
        new("vat.allocation_undeclared_from", "vat", "Tử số phân bổ thuế đầu vào gồm doanh thu không phải kê khai thuế, từ ngày", D(VatAllocationRules.UndeclaredCountsFrom),
            "Tờ khai 01/GTGT (phân bổ thuế đầu vào dùng chung)", "Nghị định 144/2026/NĐ-CP"),
        new("vat.allocation_no_revenue", "vat", "Phân bổ thuế đầu vào dùng chung khi kỳ không có doanh thu", "Kế toán ghi tỷ lệ và căn cứ",
            "Tờ khai 01/GTGT (phân bổ thuế đầu vào dùng chung)", "Khoản 2 Điều 23 Nghị định 181/2025/NĐ-CP"),
        new("vat.form_01_from", "vat", "Mẫu 01/GTGT có chỉ tiêu [32b], [34a], áp dụng từ kỳ", D(VatAllocationRules.NewFormFrom), "Tờ khai 01/GTGT", "Thông tư 89/2026/TT-BTC"),
        new("tax.contractor_due", "tax", "Hạn khai, nộp thuế nhà thầu nước ngoài", "Ngày thứ 10 (từng lần phát sinh) / ngày 20 tháng sau (theo tháng)",
            "Theo dõi nộp thuế (thuế nhà thầu)", "Luật 108/2025/QH15, Nghị định 252/2026/NĐ-CP"),
        new("einvoice.xml_version", "einvoice", "Phiên bản định dạng XML hoá đơn điện tử", EInvoiceRules.FormatVersion, "Lập / phát hành hoá đơn điện tử", "QĐ 1233/QĐ-CT"),
        new("einvoice.nd254_from", "einvoice", "Ngày hoá đơn chuyển sang loại theo Nghị định 254/2026/NĐ-CP", D(EInvoiceRules.Nd254From), "Hoá đơn điện tử (loại hoá đơn liên quan)",
            "Nghị định 254/2026/NĐ-CP"),
        new("einvoice.tt91_from", "einvoice", "Ngày áp dụng mẫu tờ khai / thông báo theo Thông tư 91/2026/TT-BTC", D(EInvoiceRegistrationRules.Tt91From),
            "Đăng ký sử dụng hoá đơn, thông báo hoá đơn sai", "Thông tư 91/2026/TT-BTC"),
        new("einvoice.error_notice_from", "einvoice", "Ngày áp dụng mẫu 04/SS-HĐĐT mới", D(ErrorNoticeRules.NewFormFrom), "Thông báo hoá đơn điện tử đã lập sai",
            "Nghị định 70/2025/NĐ-CP"),
        new("cit.related_party", "cit", "Văn bản quản lý thuế giao dịch liên kết", RelatedParty.Decree, "Giao dịch liên kết, phụ lục kê khai, giới hạn chi phí lãi vay",
            RelatedParty.Decree),
        new("loan.max_late_interest", "loan", "Trần lãi chậm trả trên tiền lãi chậm trả", LoanRules.MaxLateInterestRate.ToString("0.##", Vi) + "%/năm", "Khế ước vay / cho vay", null),
        new("loan.overdue_factor", "loan", "Hệ số lãi quá hạn mặc định so với lãi trong hạn", LoanRules.DefaultOverdueFactor.ToString("0.##", Vi), "Khế ước vay / cho vay", null),
        new("cash.denominations", "cash", "Mệnh giá tiền Việt Nam trên bảng kiểm kê quỹ",
            string.Join("; ", CashCount.Denominations.Select(x => x.ToString("N0", Vi))), "Kiểm kê quỹ tiền mặt", null),
    ];

    public static LegalParam? Find(string code) => All.FirstOrDefault(p => p.Code == code);

    public const string UserPrefix = "user.";

    /// <summary>Mã mục tự thêm: user.&lt;chữ thường, số, chấm, gạch dưới&gt;.</summary>
    public static void ValidateUserCode(string code)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, @"^user\.[a-z0-9_.]{1,50}$"))
            throw new ErpException("Mã tham số tự thêm có dạng user.<chữ thường, số, dấu chấm, gạch dưới> (tối đa 55 ký tự).");
    }

    /// <summary>Trạng thái cần xử lý của một tham số: hạn soát, văn bản căn cứ, ngày hết hiệu lực ghi trong phần mềm.</summary>
    public static List<string> Issues(DateTime today, DateTime? nextReview, DateTime? reviewedAt, string? docStatus, DateTime? docTo, DateTime? validUntil, int soonDays = 60)
    {
        var list = new List<string>();
        if (reviewedAt is null) list.Add("Chưa soát lần nào");
        else if (nextReview is { } n && n.Date < today) list.Add($"Quá hạn soát (hạn {D(n)})");
        else if (nextReview is { } n2 && n2.Date <= today.AddDays(soonDays)) list.Add($"Sắp đến hạn soát ({D(n2)})");
        if (docStatus is "replaced" or "expired") list.Add(docStatus == "replaced" ? "Văn bản căn cứ đã bị thay thế" : "Văn bản căn cứ đã hết hiệu lực");
        else if (docTo is { } t && t.Date < today) list.Add($"Văn bản căn cứ hết hiệu lực từ {D(t.AddDays(1))}");
        else if (docTo is { } t2 && t2.Date <= today.AddDays(soonDays)) list.Add($"Văn bản căn cứ sắp hết hiệu lực ({D(t2)})");
        if (validUntil is { } v && v.Date < today) list.Add($"Giá trị trong phần mềm chỉ áp dụng đến {D(v)} — cần cập nhật phiên bản");
        else if (validUntil is { } v2 && v2.Date <= today.AddDays(soonDays)) list.Add($"Giá trị trong phần mềm áp dụng đến {D(v2)} — theo dõi văn bản gia hạn / thay thế");
        return list;
    }

    public static DateTime NextReview(DateTime reviewedOn, int months) => reviewedOn.Date.AddMonths(months);
}
