namespace ScarletSails.Erp.Api.Domain;

/// <summary>Một khoản nợ đem xoá: số xoá và phần bù bằng dự phòng đã trích (phần còn lại vào chi phí quản lý).</summary>
public sealed record WriteOffPart(decimal Amount, decimal ProvisionUsed);

/// <summary>
/// Xoá nợ phải thu không có khả năng thu hồi (TT 48/2019 Điều 8; hạch toán TT 200 TK 229): tổn thất bù bằng dự phòng nợ phải thu khó đòi
/// (Nợ 2293), phần thiếu vào chi phí quản lý (Nợ 642) / Có TK phải thu; khoản đã xoá theo dõi ngoài bảng tối thiểu 10 năm; thu hồi được ghi thu nhập khác.
/// </summary>
public static class BadDebtRules
{
    /// <summary>Thời hạn theo dõi tối thiểu sau khi xoá (năm).</summary>
    public const int TrackYears = 10;

    public static DateTime TrackUntil(DateTime writeOffDate) => writeOffDate.Date.AddYears(TrackYears);

    /// <summary>
    /// Gợi ý phần dùng dự phòng cho từng khoản theo thứ tự: không quá số xoá, không quá dự phòng tính theo tuổi nợ của khoản,
    /// tổng không quá số dư Có TK dự phòng.
    /// </summary>
    public static decimal[] SuggestProvisionUse(IReadOnlyList<(decimal Amount, decimal Provision)> items, decimal available)
    {
        var left = Math.Max(0, available);
        var r = new decimal[items.Count];
        for (var k = 0; k < items.Count; k++)
        {
            r[k] = Math.Min(left, Math.Min(items[k].Amount, Math.Max(0, items[k].Provision)));
            left -= r[k];
        }
        return r;
    }

    /// <summary>Kiểm số xoá / phần dùng dự phòng; trả thông báo lỗi hoặc null.</summary>
    public static string? Validate(IReadOnlyList<WriteOffPart> parts, decimal available)
    {
        if (parts.Count == 0) return "Chưa chọn khoản nợ nào để xoá.";
        foreach (var p in parts)
        {
            if (p.Amount <= 0) return "Số xoá phải lớn hơn 0.";
            if (decimal.Round(p.Amount, 0) != p.Amount || decimal.Round(p.ProvisionUsed, 0) != p.ProvisionUsed) return "Số xoá, số dùng dự phòng không có số lẻ.";
            if (p.ProvisionUsed < 0) return "Số dùng dự phòng không âm.";
            if (p.ProvisionUsed > p.Amount) return "Số dùng dự phòng không được lớn hơn số xoá của khoản đó.";
        }
        var used = parts.Sum(p => p.ProvisionUsed);
        if (used > Math.Max(0, available))
            return $"Tổng số dùng dự phòng {FinancialReports.Fmt(used)} lớn hơn số dư dự phòng {FinancialReports.Fmt(Math.Max(0, available))}.";
        return null;
    }

    /// <summary>Bút toán xoá một khoản: (TK Nợ, TK Có, số tiền).</summary>
    public static List<(string Debit, string Credit, decimal Amount)> Lines(WriteOffPart p, string receivable, string provisionAccount, string expenseAccount)
    {
        var lines = new List<(string, string, decimal)>();
        if (p.ProvisionUsed > 0) lines.Add((provisionAccount, receivable, p.ProvisionUsed));
        if (p.Amount - p.ProvisionUsed > 0) lines.Add((expenseAccount, receivable, p.Amount - p.ProvisionUsed));
        return lines;
    }
}

/// <summary>Dự phòng giảm giá hàng tồn kho (TT 48/2019 Điều 4): mức trích = số lượng tồn × (giá gốc − giá trị thuần có thể thực hiện được), từng mặt hàng.</summary>
public static class InventoryProvisionRules
{
    /// <summary>Mức dự phòng của một mặt hàng (đồng chẵn): giá trị gốc tồn − số lượng × giá trị thuần đơn vị; không âm.</summary>
    public static decimal Line(decimal quantity, decimal cost, decimal nrvPrice)
        => quantity <= 0 ? 0 : Math.Max(0, Math.Round(cost - quantity * nrvPrice, 0, MidpointRounding.AwayFromZero));
}
