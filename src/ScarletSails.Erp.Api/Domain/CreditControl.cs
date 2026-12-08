using System.Globalization;

namespace ScarletSails.Erp.Api.Domain;

/// <param name="IncludeOrders">Cộng phần chưa lập hoá đơn của đơn bán đang mở vào dư nợ khi kiểm hạn mức.</param>
public sealed record CreditPolicy(string Mode, bool BlockOverdue, int GraceDays, bool IncludeOrders = true)
{
    public static readonly CreditPolicy Default = new("warn", true, 0, true);
}

/// <param name="Limit">Hạn mức nợ (null / 0 = không đặt).</param>
/// <param name="Balance">Dư nợ phải thu hiện tại (không tính chứng từ đang lưu).</param>
/// <param name="Adding">Số chứng từ đang lưu làm tăng nợ (hoá đơn / phần tăng của đơn hàng).</param>
/// <param name="OpenOrders">Phần chưa lập hoá đơn của các đơn bán đang mở (không gồm phần tăng của chứng từ đang lưu).</param>
/// <param name="LimitGroup">Tên nhóm khách khi hạn mức lấy theo nhóm (khách chưa đặt hạn mức riêng).</param>
/// <param name="Increase">Phần chứng từ làm tăng nợ so với trước khi sửa (sửa đơn hàng: số mới − số cũ); null = bằng Adding. Chỉ chặn khi &gt; 0.</param>
public sealed record CreditState(decimal? Limit, decimal Balance, decimal Adding, decimal OverdueAmount, int MaxDaysOverdue,
    decimal OpenOrders = 0, string? LimitGroup = null, decimal? Increase = null)
{
    /// <summary>Tổng nợ sau chứng từ: dư nợ + đơn bán đang mở khác + chứng từ này.</summary>
    public decimal After => Balance + OpenOrders + Math.Max(Adding, 0);

    public decimal Rise => Increase ?? Adding;
}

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
        var after = s.After;
        var over = s.Limit is > 0 && after > s.Limit.Value;
        var overBy = over ? after - s.Limit!.Value : 0;
        var overdue = s.OverdueAmount > 0 && s.MaxDaysOverdue > p.GraceDays;
        var msgs = new List<string>();
        if (over)
            msgs.Add($"Vượt hạn mức nợ {Vnd(overBy)}: dư nợ {Vnd(s.Balance)}{(s.OpenOrders != 0 ? $" + đơn bán đang mở {Vnd(s.OpenOrders)}" : "")}"
                + $" + chứng từ này {Vnd(Math.Max(s.Adding, 0))} = {Vnd(after)}, hạn mức {Vnd(s.Limit!.Value)}{(s.LimitGroup is null ? "" : $" (theo nhóm {s.LimitGroup})")}.");
        if (overdue)
            msgs.Add($"Khách đang nợ quá hạn {Vnd(s.OverdueAmount)} (lâu nhất {s.MaxDaysOverdue} ngày).");
        var blocked = p.Mode == "block" && s.Rise > 0 && (over || (p.BlockOverdue && overdue));
        return new(over, overBy, overdue, blocked, msgs);
    }
}
