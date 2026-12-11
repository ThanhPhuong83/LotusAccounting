namespace ScarletSails.Erp.Api.Domain;

/// <summary>Giá thành định mức / kế hoạch một đơn vị sản phẩm, áp dụng từ ngày (134).</summary>
public sealed record StandardCost(int ItemId, DateTime EffectiveFrom, decimal Material, decimal Labor, decimal Machine, decimal Overhead)
{
    public decimal Total => Material + Labor + Machine + Overhead;
}

/// <summary>Chọn giá định mức còn hiệu lực và so sánh giá thành thực tế với định mức.</summary>
public static class StandardCosts
{
    /// <summary>Giá định mức còn hiệu lực tại ngày (bản có ngày áp dụng lớn nhất ≤ ngày) cho từng sản phẩm.</summary>
    public static Dictionary<int, StandardCost> Effective(IEnumerable<StandardCost> all, DateTime asOf)
        => all.Where(s => s.EffectiveFrom.Date <= asOf.Date).GroupBy(s => s.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.EffectiveFrom).First());

    /// <summary>
    /// Chênh lệch thực tế − định mức của một sản phẩm trong kỳ: tổng định mức = SL × giá định mức; chênh lệch &gt; 0 là vượt định mức.
    /// Tỷ lệ % theo tổng định mức (null khi không có định mức).
    /// </summary>
    public static (decimal NormAmount, decimal Variance, decimal? Rate) Variance(decimal quantity, decimal actualAmount, decimal? normUnit)
    {
        if (normUnit is not decimal n || n <= 0) return (0, 0, null);
        var norm = decimal.Round(quantity * n, 0, MidpointRounding.AwayFromZero);
        var v = actualAmount - norm;
        return (norm, v, norm == 0 ? null : decimal.Round(v * 100 / norm, 1));
    }
}
