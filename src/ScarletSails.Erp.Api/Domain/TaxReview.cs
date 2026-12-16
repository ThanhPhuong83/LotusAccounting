using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Agent Thuế (255): tờ khai đã nộp mà số liệu sổ sách đổi thì xử lý thế nào. Căn cứ: khoản 5 Điều 12 Luật Quản lý thuế 108/2025/QH15 và Điều 12 Nghị định 252/2026/NĐ-CP (khai bổ sung trong 5 năm, trước khi
/// công bố quyết định thanh tra, kiểm tra; tăng số phải nộp thì nộp thêm và nộp tiền chậm nộp); sai sót thuế GTGT đầu vào theo Nghị định 181/2025/NĐ-CP (tăng số phải nộp: khai kỳ phát sinh; giảm số phải nộp hoặc
/// chỉ đổi số chuyển kỳ sau: khai vào kỳ phát hiện).
/// </summary>
public static class TaxReviewRules
{
    public sealed class Config
    {
        /// <summary>Nhắc trước hạn bao nhiêu ngày.</summary>
        public int WarnDays { get; set; } = 7;
        /// <summary>So lại tờ khai đã nộp của bao nhiêu tháng gần đây.</summary>
        public int LookBackMonths { get; set; } = 12;
    }

    /// <summary>Thời hạn khai bổ sung tính từ ngày hết hạn nộp hồ sơ khai thuế.</summary>
    public const int SupplementYears = 5;

    /// <param name="Kind">amend: khai bổ sung cho kỳ đó; current: khai vào kỳ phát hiện; carry: chỉ số chuyển từ kỳ trước đổi; minor: chỉ doanh số đổi, số thuế không đổi; none: không đổi; expired: quá 5 năm.</param>
    /// <param name="More">Số thuế phải nộp tăng (+) / giảm (−).</param>
    /// <param name="Carry">Số còn được khấu trừ chuyển kỳ sau tăng (+) / giảm (−).</param>
    public sealed record Advice(string Kind, string Level, decimal More, decimal Carry, string Text);

    public static Advice Vat(IReadOnlyDictionary<string, decimal> declared, IReadOnlyDictionary<string, decimal> now, DateTime due, DateTime today)
    {
        decimal D(string k) => now.GetValueOrDefault(k) - declared.GetValueOrDefault(k);
        var diff = TaxFilingRules.Diff(declared, now);
        if (diff.Count == 0) return new("none", "info", 0, 0, "");
        var (more, carry) = (D("40"), D("43"));
        // Phần do số liệu của chính kỳ: thuế đầu ra [28], thuế đầu vào được khấu trừ [25]; phần do kỳ trước chuyển sang: [22].
        bool output = D("28") != 0, input = D("25") != 0 || D("24") != 0, prior = D("22") != 0;
        var late = today.Date > due.Date.AddYears(SupplementYears);
        if (more == 0 && carry == 0) return new("minor", "info", 0, 0, "Số thuế không đổi, chỉ đổi doanh số hoặc giá trị hàng hoá trên tờ khai. Khai bổ sung nếu cần số liệu đúng.");
        if (!output && !input && prior) return new("carry", "info", more, carry, "Chỉ số thuế chuyển từ kỳ trước sang đổi, do kỳ trước đã khai bổ sung. Không khai bổ sung kỳ này: khai chênh lệch vào [37] hoặc [38] của kỳ đang khai, ở màn Tờ khai thuế GTGT, mục Phân bổ, điều chỉnh.");
        if (more > 0)
            return late ? Expired(more, carry)
                : new("amend", "high", more, carry, $"Số phải nộp tăng {V(more)}. Lập tờ khai bổ sung cho kỳ này, nộp thêm tiền thuế và tiền chậm nộp. Phải khai trước khi cơ quan thuế công bố quyết định thanh tra, kiểm tra.");
        if (!output && input)
            return new("current", "warn", more, carry, $"{(more < 0 ? $"Thuế đầu vào thay đổi làm số phải nộp giảm {V(-more)}" : $"Thuế đầu vào thay đổi làm số chuyển kỳ sau {(carry > 0 ? "tăng" : "giảm")} {V(Math.Abs(carry))}")}. "
                + "Không khai bổ sung kỳ cũ: khai vào kỳ phát hiện. Đổi ngày hạch toán chứng từ sang kỳ đang khai; nếu là điều chỉnh số đã khai thì ghi vào [37] hoặc [38] của kỳ đang khai.");
        if (late) return carry < 0 ? Expired(more, carry) : new("expired", "info", more, carry, "Đã quá 5 năm kể từ hạn nộp tờ khai: không khai bổ sung được.");
        return new("amend", carry < 0 ? "warn" : "info", more, carry, more < 0 ? $"Số phải nộp giảm {V(-more)}. Được khai bổ sung để điều chỉnh giảm; phần đã nộp thừa xử lý theo quy định."
            : $"Số chuyển kỳ sau {(carry > 0 ? "tăng" : "giảm")} {V(Math.Abs(carry))}. Lập tờ khai bổ sung cho kỳ này, chênh lệch khai vào [37] hoặc [38] của kỳ phát hiện.");
    }

    public static Advice Pit(IReadOnlyDictionary<string, decimal> declared, IReadOnlyDictionary<string, decimal> now, DateTime due, DateTime today)
    {
        if (TaxFilingRules.Diff(declared, now).Count == 0) return new("none", "info", 0, 0, "");
        var more = now.GetValueOrDefault("pit") - declared.GetValueOrDefault("pit");
        if (more == 0) return new("minor", "info", 0, 0, "Số thuế đã khấu trừ không đổi, chỉ đổi số người hoặc thu nhập. Khai bổ sung nếu cần số liệu đúng.");
        if (today.Date > due.Date.AddYears(SupplementYears)) return more > 0 ? Expired(more, 0) : new("expired", "info", more, 0, "Đã quá 5 năm kể từ hạn nộp tờ khai: không khai bổ sung được.");
        return more > 0 ? new("amend", "high", more, 0, $"Thuế TNCN đã khấu trừ tăng {V(more)}. Lập tờ khai bổ sung cho kỳ này, nộp thêm tiền thuế và tiền chậm nộp.")
            : new("amend", "info", more, 0, $"Thuế TNCN đã khấu trừ giảm {V(-more)}. Được khai bổ sung để điều chỉnh giảm.");
    }

    private static Advice Expired(decimal more, decimal carry)
        => new("expired", "high", more, carry, "Đã quá 5 năm kể từ hạn nộp tờ khai: không khai bổ sung được nữa, nhưng được nộp hồ sơ giải trình với cơ quan thuế (khoản 8 Điều 12 Nghị định 252/2026/NĐ-CP).");

    /// <summary>Mức nhắc theo hạn nộp: quá hạn hoặc còn không quá 3 ngày là gấp.</summary>
    public static string DueLevel(DateTime due, DateTime today, int warnDays) => due.Date <= today.Date.AddDays(3) ? "high" : due.Date <= today.Date.AddDays(warnDays) ? "warn" : "info";

    /// <summary>Độ gấp để biết việc đã bỏ qua có phải hiện lại không.</summary>
    public static decimal Urgency(string level) => level switch { "high" => 3, "warn" => 2, _ => 1 };

    public static string DueText(DateTime due, DateTime today)
        => (due.Date - today.Date).Days switch
        {
            < 0 and var n => $"quá hạn {-n} ngày (hạn {D(due)})",
            0 => "hạn hôm nay",
            var n => $"hạn {D(due)}, còn {n} ngày",
        };

    /// <summary>Các kỳ đã kết thúc, mới nhất trước: (năm, kỳ) của tháng hoặc quý, không trước ngày <paramref name="first"/>.</summary>
    public static List<(int Year, int Period)> Ended(bool quarterly, DateTime today, DateTime first, int months)
    {
        var list = new List<(int, int)>();
        var start = quarterly ? new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1) : new DateTime(today.Year, today.Month, 1);
        var step = quarterly ? 3 : 1;
        for (var m = start.AddMonths(-step); m.AddMonths(step) > first.Date && list.Count * step < months; m = m.AddMonths(-step)) list.Add((m.Year, quarterly ? (m.Month + 2) / 3 : m.Month));
        return list;
    }

    private static string V(decimal v) => v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN"));
    private static string D(DateTime d) => d.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);
}
