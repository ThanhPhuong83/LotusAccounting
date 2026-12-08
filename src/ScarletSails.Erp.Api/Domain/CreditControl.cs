using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

public sealed record CreditPolicy(string Mode, bool BlockOverdue, int GraceDays)
{
    public static readonly CreditPolicy Default = new("warn", true, 0);
}

/// <param name="Limit">Hạn mức nợ (null / 0 = không đặt).</param>
/// <param name="Balance">Dư nợ phải thu hiện tại (không tính chứng từ đang lưu).</param>
/// <param name="Adding">Số chứng từ đang lưu làm tăng nợ (hoá đơn / phần tăng của đơn hàng).</param>
public sealed record CreditState(decimal? Limit, decimal Balance, decimal Adding, decimal OverdueAmount, int MaxDaysOverdue);

public sealed record CreditResult(bool OverLimit, decimal OverBy, bool Overdue, bool Blocked, List<string> Messages)
{
    public bool HasIssue => OverLimit || Overdue;
}

/// <summary>Đánh giá hạn mức nợ: vượt hạn mức (dư nợ + số mới &gt; hạn mức), nợ quá hạn quá số ngày cho phép; chặn hay chỉ cảnh báo theo chế độ.</summary>
public static class CreditControl
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string Vnd(decimal v) => v.ToString("#,0", Vi);

    public static CreditResult Evaluate(CreditPolicy p, CreditState s)
    {
        if (p.Mode == "off") return new(false, 0, false, false, []);
        var after = s.Balance + Math.Max(s.Adding, 0);
        var over = s.Limit is > 0 && after > s.Limit.Value;
        var overBy = over ? after - s.Limit!.Value : 0;
        var overdue = s.OverdueAmount > 0 && s.MaxDaysOverdue > p.GraceDays;
        var msgs = new List<string>();
        if (over)
            msgs.Add($"Vượt hạn mức nợ {Vnd(overBy)}: dư nợ {Vnd(s.Balance)} + chứng từ này {Vnd(Math.Max(s.Adding, 0))} = {Vnd(after)}, hạn mức {Vnd(s.Limit!.Value)}.");
        if (overdue)
            msgs.Add($"Khách đang nợ quá hạn {Vnd(s.OverdueAmount)} (lâu nhất {s.MaxDaysOverdue} ngày).");
        var blocked = p.Mode == "block" && s.Adding > 0 && (over || (p.BlockOverdue && overdue));
        return new(over, overBy, overdue, blocked, msgs);
    }
}
