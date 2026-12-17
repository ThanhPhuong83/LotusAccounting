namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Chi phí trên mức bình thường (273). Nhân công: giờ công thực tế vượt giờ chuẩn quá tỷ lệ đơn vị khai. Chi phí chung cố định: phần ứng với công suất chưa dùng khi chạy dưới
/// công suất bình thường (VAS 02, TT 99/2025). Cả hai ghi Nợ 632, không vào giá thành.
/// </summary>
public static class AbnormalCost
{
    /// <summary>Giờ công chuẩn của một lượt báo cáo: (giờ chuẩn bị nếu là lượt đầu của công đoạn + giờ máy một sản phẩm × số làm) × số người.</summary>
    public static decimal StandardLabor(decimal setup, decimal run, decimal crew, decimal quantity, bool first)
        => decimal.Round(((first ? setup : 0) + run * quantity) * crew, 3, MidpointRounding.AwayFromZero);

    /// <summary>Giờ công vượt mức bình thường: thực tế trừ giờ chuẩn cộng tỷ lệ cho phép.</summary>
    public static decimal LaborExcessHours(decimal actual, decimal standard, decimal ratePercent)
        => Math.Max(0, decimal.Round(actual - standard * (1 + ratePercent / 100), 3, MidpointRounding.AwayFromZero));

    /// <summary>Phần chi phí tương ứng: chi phí × phần / tổng, làm tròn đồng, không quá chi phí.</summary>
    public static decimal Share(decimal cost, decimal part, decimal whole)
        => whole <= 0 || part <= 0 || cost <= 0 ? 0 : Math.Min(cost, decimal.Round(cost * part / whole, 0, MidpointRounding.AwayFromZero));

    /// <summary>Chi phí chung cố định không phân bổ: chi phí × (1 − thực tế / bình thường); đạt hoặc vượt công suất thì 0.</summary>
    public static decimal Idle(decimal fixedCost, decimal actual, decimal normal)
        => normal <= 0 || actual >= normal ? 0 : Share(fixedCost, normal - Math.Max(0, actual), normal);

    /// <summary>Công suất bình thường của tháng: số riêng của tháng nếu có khai (286), không thì số chung.</summary>
    public static decimal HoursFor(decimal baseHours, IReadOnlyDictionary<(int Year, int Month), decimal>? months, int year, int month)
        => months is not null && months.TryGetValue((year, month), out var h) ? h : baseHours;

    /// <summary>TK chi phí thuộc danh sách khai là cố định (khai TK cha thì gồm mọi TK con).</summary>
    public static bool IsFixed(string account, IEnumerable<string> fixedAccounts) => fixedAccounts.Any(f => account.StartsWith(f, StringComparison.Ordinal));
}
