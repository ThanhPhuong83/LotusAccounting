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
}
