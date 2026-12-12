namespace ScarletSails.Erp.Api.Domain;

/// <summary>Hợp đồng dịch vụ / bảo trì (146).</summary>
public static class ServiceContractRules
{
    /// <summary>Các kỳ bảo trì định kỳ: ngày bắt đầu + k × chu kỳ (k = 1, 2…) đến hết hạn hợp đồng; chu kỳ 0 = không bảo trì định kỳ.</summary>
    public static List<DateTime> Visits(DateTime start, DateTime end, int intervalMonths)
    {
        var list = new List<DateTime>();
        if (intervalMonths <= 0) return list;
        for (var k = 1; ; k++)
        {
            var d = start.Date.AddMonths(k * intervalMonths);
            if (d > end.Date) break;
            list.Add(d);
        }
        return list;
    }

    /// <summary>
    /// Số tháng phân bổ phí hợp đồng: số tháng từ ngày bắt đầu đến hết ngày hết hạn (01/01 → 31/12 = 12; 15/01 → 14/01 năm sau = 12), lẻ ngày làm tròn lên một tháng.
    /// Phân bổ bắt đầu từ tháng của ngày bắt đầu.
    /// </summary>
    public static int FeeMonths(DateTime start, DateTime end)
    {
        var s = start.Date;
        var stop = end.Date.AddDays(1);
        var n = (stop.Year - s.Year) * 12 + stop.Month - s.Month;
        if (s.AddMonths(n) > stop) n--;
        if (s.AddMonths(n) < stop) n++;
        return Math.Max(1, n);
    }

    /// <summary>Mã khoản doanh thu chưa thực hiện tự lập cho hợp đồng (tối đa 30 ký tự).</summary>
    public static string DeferredCode(string contractCode)
    {
        var c = "DV-" + contractCode.Trim();
        return c.Length <= 30 ? c : c[..30];
    }
}
