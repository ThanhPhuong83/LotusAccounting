namespace ScarletSails.Erp.Api.Domain;

/// <summary>Chính sách hoa hồng (145).</summary>
public sealed record CommissionRule(int Id, string Name, int? SalespersonId, int? ItemGroupId, int? ItemId, string Basis, decimal Rate,
    DateTime? FromDate, DateTime? ToDate);

/// <summary>Dòng hoá đơn bán (Sign = 1) / hàng bán trả lại (Sign = −1) tính hoa hồng: doanh thu thuần, giá vốn (VND).</summary>
public sealed record CommissionLine(long VoucherId, DateTime Date, int SalespersonId, int ItemId, int? ItemGroupId, decimal Net, decimal Cost, int Sign);

public static class CommissionRules
{
    /// <summary>Độ cụ thể: NV (4) + mặt hàng (2) / nhóm hàng (1); null = chính sách không khớp dòng.</summary>
    public static int? Score(CommissionRule r, CommissionLine l)
    {
        if (r.SalespersonId is int sp && sp != l.SalespersonId) return null;
        if (r.ItemId is int it && it != l.ItemId) return null;
        if (r.ItemGroupId is int g && g != l.ItemGroupId) return null;
        if (r.FromDate is DateTime f && l.Date.Date < f.Date) return null;
        if (r.ToDate is DateTime t && l.Date.Date > t.Date) return null;
        return (r.SalespersonId is null ? 0 : 4) + (r.ItemId is not null ? 2 : r.ItemGroupId is not null ? 1 : 0);
    }

    /// <summary>Chính sách áp cho dòng: cụ thể nhất; bằng nhau thì hiệu lực từ ngày muộn hơn, rồi lập sau.</summary>
    public static CommissionRule? Pick(IEnumerable<CommissionRule> rules, CommissionLine l)
        => rules.Select(r => (r, s: Score(r, l))).Where(x => x.s is not null)
            .OrderByDescending(x => x.s).ThenByDescending(x => x.r.FromDate ?? DateTime.MinValue).ThenByDescending(x => x.r.Id)
            .Select(x => x.r).FirstOrDefault();

    /// <summary>Hoa hồng của dòng: căn cứ (doanh thu thuần hoặc lãi gộp) × tỷ lệ, làm tròn đồng, mang dấu của dòng (trả lại = âm).</summary>
    public static decimal Amount(CommissionRule r, CommissionLine l)
    {
        var basis = r.Basis == "gross" ? l.Net - l.Cost : l.Net;
        return l.Sign * decimal.Round(basis * r.Rate / 100, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Phần được hưởng theo tiền đã thu (tỷ lệ 0–1) — ghi nhận khi thu tiền.</summary>
    public static decimal Earned(decimal commission, decimal collectedRatio)
        => decimal.Round(commission * Math.Clamp(collectedRatio, 0, 1), 0, MidpointRounding.AwayFromZero);
}
